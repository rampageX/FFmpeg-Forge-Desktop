/*
 * ForgeWinky - FFmpeg Forge helper for WinkyUpscaler 2 (Luca Castelli, getwinky.me, Apache-2.0).
 *
 * Runs the official ONNX files with ONNX Runtime (Microsoft, MIT): DirectML on Windows (any DirectX 12 graphics card),
 * processor otherwise. No Python, nothing to install.
 *
 * stdin : raw RGB24 frames (W x H)          stdout: raw RGB24 frames (W*S x H*S)
 * usage : ForgeWinky -w W -h H -model file.onnx [-s 1|2|3|4] [-device auto|gpu|cpu] [-tile N] [-state file] [-adapter N] [-net 4|1] [-up 2|4 -noise]
 *         ForgeWinky -probe                 lists the graphics cards
 *
 * -net 1: networks that keep the size (MIRNet-v2: the picture is enlarged before it arrives here). They look at the whole tile to
 * weigh its content, so neighbouring tiles are blended over 64 pixels instead of joined.
 *
 * -up 2|4 -noise: Steppe 2.1 (enlarges x2 or x4 by itself, blended tiles too). Its graph has one noise input per doubling. The noise
 * depends only on the place in the whole picture, so tiles agree where they overlap and a still picture gives the same result in
 * every frame of a video.
 *
 * The network is x4. For x1, x2 and x3 its result is averaged over the area of each output pixel.
 * The picture is cut in tiles of one size (the graph is compiled once) that overlap; the joint is in the middle of the overlap.
 * The first use of a graphics card is checked: one tile is computed by the card and by the processor. If the two differ,
 * the processor is used. A card that passed is remembered in the -state file.
 *
 * License: GPL-3.0-or-later (FFmpeg Forge).
 */
#include "onnxruntime_c_api.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dxgi.h>
#include <fcntl.h>
#include <io.h>
#include <shellapi.h>
#else
#include <dlfcn.h>
#include <unistd.h>
#include <limits.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif
#endif

typedef unsigned char u8;
static const OrtApi *A;
static void die(const std::string &m, int c = 1) { fprintf(stderr, "ForgeWinky: %s\n", m.c_str()); fflush(stderr); std::_Exit(c); }
static bool okay(OrtStatus *s, std::string &err) { if (!s) return true; err = A->GetErrorMessage(s); A->ReleaseStatus(s); return false; }
static void must(OrtStatus *s) { std::string e; if (!okay(s, e)) die(e); }

#ifdef _WIN32
typedef std::wstring path_t;
static path_t wide(const std::string &s) { int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, 0, 0); std::wstring w(n ? n - 1 : 0, 0); if (n) MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, &w[0], n); return w; }
static std::string narrow(const wchar_t *w) { int n = WideCharToMultiByte(CP_UTF8, 0, w, -1, 0, 0, 0, 0); std::string s(n ? n - 1 : 0, 0); if (n) WideCharToMultiByte(CP_UTF8, 0, w, -1, &s[0], n, 0, 0); return s; }
static path_t exedir() { wchar_t b[4096]; DWORD n = GetModuleFileNameW(0, b, 4096); std::wstring p(b, n); return p.substr(0, p.find_last_of(L"\\/")); }
static FILE *openf(const std::string &p, const char *m) { return _wfopen(wide(p).c_str(), wide(m).c_str()); }
#else
typedef std::string path_t;
static path_t wide(const std::string &s) { return s; }
static path_t exedir()
{
    char b[4096]; b[0] = 0;
#ifdef __APPLE__
    uint32_t n = sizeof b; _NSGetExecutablePath(b, &n);
#else
    ssize_t n = readlink("/proc/self/exe", b, sizeof b - 1); if (n > 0) b[n] = 0;
#endif
    std::string p(b); size_t i = p.find_last_of('/'); return i == std::string::npos ? "." : p.substr(0, i);
}
static FILE *openf(const std::string &p, const char *m) { return fopen(p.c_str(), m); }
#endif

struct Card { int index = -1; std::string name; unsigned long long vram = 0; std::string driver; };
#ifdef _WIN32
/* graphics cards in the order DirectML numbers them */
static std::vector<Card> cards()
{
    std::vector<Card> r; HMODULE d = LoadLibraryExW(L"dxgi.dll", 0, LOAD_LIBRARY_SEARCH_SYSTEM32); if (!d) return r;
    typedef HRESULT(WINAPI * F)(REFIID, void **); F f = (F)(void *)GetProcAddress(d, "CreateDXGIFactory1"); IDXGIFactory1 *fac = 0;
    static const GUID iid = {0x770aae78, 0xf26f, 0x4dba, {0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87}}, iidDev = {0x54ec77fa, 0x1377, 0x44e6, {0x8c, 0x32, 0x88, 0xfd, 0x5f, 0x44, 0xc8, 0x4c}};
    if (!f || FAILED(f(iid, (void **)&fac))) return r; IDXGIAdapter1 *a = 0;
    for (UINT i = 0; fac->EnumAdapters1(i, &a) == S_OK; i++)
    {
        DXGI_ADAPTER_DESC1 x; if (SUCCEEDED(a->GetDesc1(&x)) && !(x.Flags & DXGI_ADAPTER_FLAG_SOFTWARE))
        {
            Card c; c.index = (int)i; c.name = narrow(x.Description); c.vram = x.DedicatedVideoMemory; LARGE_INTEGER v; v.QuadPart = 0; if (SUCCEEDED(a->CheckInterfaceSupport(iidDev, &v))) { char b[64]; snprintf(b, sizeof b, "%lx.%lx", (unsigned long)v.HighPart, (unsigned long)v.LowPart); c.driver = b; } r.push_back(c);
        }
        a->Release();
    }
    fac->Release(); return r;
}
#else
static std::vector<Card> cards() { return std::vector<Card>(); }
#endif

/* ------------------------------------------------------------------------------------------------ ONNX Runtime */
static void *lib;
static void *sym(const char *n)
{
#ifdef _WIN32
    return (void *)GetProcAddress((HMODULE)lib, n);
#else
    return dlsym(lib, n);
#endif
}
static void load()
{
#ifdef _WIN32
    std::wstring p = exedir() + L"\\onnxruntime.dll"; lib = (void *)LoadLibraryExW(p.c_str(), 0, LOAD_WITH_ALTERED_SEARCH_PATH);      /* its own DirectML.dll and C++ runtime, not older ones of the system */
    if (!lib) die("onnxruntime.dll could not be loaded (error " + std::to_string(GetLastError()) + "). Extract the FFmpeg Forge archive again; Windows 10 version 1903 or later is needed.");
#else
#ifdef __APPLE__
    std::string p = exedir() + "/libonnxruntime.dylib";
#else
    std::string p = exedir() + "/libonnxruntime.so.1";
#endif
    lib = dlopen(p.c_str(), RTLD_NOW); if (!lib) die(std::string("ONNX Runtime could not be loaded: ") + dlerror());
#endif
    const OrtApiBase *(ORT_API_CALL * b)() = (const OrtApiBase *(ORT_API_CALL *)())sym("OrtGetApiBase"); if (!b) die("OrtGetApiBase is missing"); A = b()->GetApi(18); if (!A) die("this ONNX Runtime is too old");
}

struct Net
{
    OrtSession *s = 0; OrtMemoryInfo *mi = 0; int w = 0, h = 0, up = 4, passes = 0; std::vector<std::vector<float>> noise; std::vector<std::string> names;      /* one noise per doubling */
    bool open(OrtEnv *env, const std::string &model, int tw, int th, int card, bool nofuse, std::string &err)
    {
        OrtSessionOptions *o; must(A->CreateSessionOptions(&o)); w = tw; h = th; must(A->SetSessionGraphOptimizationLevel(o, ORT_ENABLE_ALL)); must(A->SetSessionLogSeverityLevel(o, 4));
        if (passes && card < 0) { must(A->DisableCpuMemArena(o)); must(A->DisableMemPattern(o)); } if (!passes) must(A->AddFreeDimensionOverrideByName(o, DIMN, 1)); must(A->AddFreeDimensionOverrideByName(o, DIMH, th)); must(A->AddFreeDimensionOverrideByName(o, DIMW, tw)); names.clear(); for (int k = 1; k <= passes; k++) { names.push_back("noise" + std::to_string(k)); must(A->AddFreeDimensionOverrideByName(o, (names.back() + "h").c_str(), (th / 8) << k)); must(A->AddFreeDimensionOverrideByName(o, (names.back() + "w").c_str(), (tw / 8) << k)); }
        bool good = true;
#ifdef _WIN32
        if (card >= 0)
        {
            must(A->DisableMemPattern(o)); must(A->SetSessionExecutionMode(o, ORT_SEQUENTIAL)); if (nofuse) must(A->AddSessionConfigEntry(o, "ep.dml.disable_graph_fusion", "1"));
            typedef OrtStatus *(ORT_API_CALL * F)(OrtSessionOptions *, int); F f = (F)sym("OrtSessionOptionsAppendExecutionProvider_DML"); if (!f) { err = "DirectML is missing"; good = false; } else good = okay(f(o, card), err);
        }
#endif
        if (good) good = okay(A->CreateSession(env, wide(model).c_str(), o, &s), err); A->ReleaseSessionOptions(o); if (good) must(A->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &mi)); return good;
    }
    void close() { if (s) A->ReleaseSession(s); if (mi) A->ReleaseMemoryInfo(mi); s = 0; mi = 0; }
    /* in: 3 x h x w, out: 3 x up*h x up*w */
    bool run(std::vector<float> &in, std::vector<float> &out, std::string &err)
    {
        int64_t di[4] = {1, 3, h, w}, d2[4] = {1, 3, h * up, w * up}; out.resize((size_t)3 * h * up * w * up); OrtValue *vi = 0, *vo = 0; must(A->CreateTensorWithDataAsOrtValue(mi, in.data(), in.size() * 4, di, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &vi)); must(A->CreateTensorWithDataAsOrtValue(mi, out.data(), out.size() * 4, d2, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &vo));
        const char *ni[4] = {INAME}, *no[] = {ONAME}; OrtValue *v[4] = {vi};
        for (int k = 1; k <= passes; k++) { int64_t dn[4] = {1, 48, (h / 8) << k, (w / 8) << k}; ni[k] = names[k - 1].c_str(); must(A->CreateTensorWithDataAsOrtValue(mi, noise[k - 1].data(), noise[k - 1].size() * 4, dn, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &v[k])); }
        bool g = okay(A->Run(s, 0, ni, v, 1 + passes, no, 1, &vo), err); for (int k = 1; k <= passes; k++) A->ReleaseValue(v[k]); A->ReleaseValue(vi); A->ReleaseValue(vo); return g;
    }
    /* normal noise of the cells of this tile; y0, x0: its place in the whole picture (multiples of 8 pixels) */
    void seed(int y0, int x0)
    {
        noise.resize(passes);
        for (int k = 1; k <= passes; k++)
        {
            int nh = (h / 8) << k, nw = (w / 8) << k, oy = (y0 / 8) << k, ox = (x0 / 8) << k; noise[k - 1].resize((size_t)48 * nh * nw); float *p = noise[k - 1].data();
            for (int c = 0; c < 48; c++) for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++)
            {
                unsigned long long z = (((unsigned long long)k << 56) ^ ((unsigned long long)c << 48) ^ ((unsigned long long)(y + oy) << 24) ^ (unsigned)(x + ox)) + 0x9e3779b97f4a7c15ull; z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9ull; z = (z ^ (z >> 27)) * 0x94d049bb133111ebull; z ^= z >> 31;
                *p++ = (float)(sqrt(-2 * log(((unsigned)(z >> 32) + .5) / 4294967296.)) * cos(6.283185307179586 * (((unsigned)z + .5) / 4294967296.)));
            }
        }
    }
    static constexpr const char *INAME = "input", *ONAME = "output", *DIMN = "batch", *DIMH = "height", *DIMW = "width";
};

/* ------------------------------------------------------------------------------------------------ frames through pipes */
static bool readAll(u8 *p, size_t n) { while (n) { size_t k = fread(p, 1, std::min(n, (size_t)1 << 22), stdin); if (!k) return false; p += k; n -= k; } return true; }
template <class T> struct Queue
{
    std::deque<T> q; std::mutex m; std::condition_variable c; bool end = false; size_t cap; explicit Queue(size_t n) : cap(n) {}
    void put(T v) { std::unique_lock<std::mutex> l(m); c.wait(l, [&] { return q.size() < cap; }); q.push_back(std::move(v)); c.notify_all(); }
    bool get(T &v) { std::unique_lock<std::mutex> l(m); c.wait(l, [&] { return !q.empty() || end; }); if (q.empty()) return false; v = std::move(q.front()); q.pop_front(); c.notify_all(); return true; }
    void stop() { std::lock_guard<std::mutex> l(m); end = true; c.notify_all(); }
};
template <class F> static void parallel(int n, F f)
{
    int t = std::max(1, std::min((int)std::thread::hardware_concurrency(), 8)); if (n < 64 || t == 1) { f(0, n); return; }
    std::vector<std::thread> v; for (int i = 0; i < t; i++) v.emplace_back([=] { f((int)((long long)n * i / t), (int)((long long)n * (i + 1) / t)); }); for (auto &x : v) x.join();
}

/* one axis: positions of the tiles and the part of each that is kept. The network works on 2 x 2 blocks of pixels, so every
   tile starts at an even position: from an odd one the same picture gives a visibly different result. */
struct Span { int at, from, to; };
static std::vector<Span> cut(int size, int tile, int pad, int al)
{
    std::vector<Span> r; int real = size; size = (size + al - 1) / al * al; if (size <= tile) { r.push_back({0, 0, real}); return r; } int U = size / al, t = tile / al, ov = (2 * pad + al - 1) / al, n = (U - t + t - ov - 1) / (t - ov) + 1; if (n < 2) n = 2;
    for (int i = 0; i < n; i++) r.push_back({(int)((long long)(U - t) * i / (n - 1)) * al, 0, real}); for (int i = 0; i + 1 < n; i++) { int m = (r[i].at + tile + r[i + 1].at) / 2; r[i].to = m; r[i + 1].from = m; } return r;
}

int run(std::vector<std::string> a)
{
    int net1 = 0, blend = 0, up = 4, passes = 0, W = 0, H = 0, S = 4, tile = 448, adapter = -1; std::string model, dev = "auto", state; bool probe = false;
    for (size_t i = 1; i < a.size(); i++)
    {
        const std::string &k = a[i]; auto v = [&]() -> std::string { if (i + 1 >= a.size()) die("missing value after " + k, 2); return a[++i]; };
        if (k == "-w") W = atoi(v().c_str()); else if (k == "-h") H = atoi(v().c_str()); else if (k == "-s") S = atoi(v().c_str()); else if (k == "-tile") tile = atoi(v().c_str()); else if (k == "-model") model = v(); else if (k == "-device") dev = v(); else if (k == "-state") state = v(); else if (k == "-adapter") adapter = atoi(v().c_str()); else if (k == "-net") net1 = v() == "1"; else if (k == "-up") up = atoi(v().c_str()) == 2 ? 2 : 4; else if (k == "-noise") passes = 1; else if (k == "-probe") probe = true; else die("unknown option " + k, 2);
    }
    auto gc = cards(); if (probe) { for (auto &c : gc) printf("%d\t%s\t%llu\t%s\n", c.index, c.name.c_str(), c.vram >> 20, c.driver.c_str()); return 0; }
    if (W < 1 || H < 1 || W > 16384 || H > 16384 || S < 1 || S > (net1 ? 1 : up) || (S == 3 && up == 2) || model.empty()) die("usage: ForgeWinky -w W -h H -model file.onnx [-s 1|2|3|4] [-device auto|gpu|cpu]", 2);
    if (net1) up = 1; if (passes) passes = up / 2; blend = net1 || passes; const int pad = 32, al = passes ? 64 : net1 ? 4 : 2, mg = passes ? 32 : 0 /* Steppe: the borders of the picture are repeated outwards, else they take a tint */; tile = std::max(128, std::min(tile, 1024)) / std::max(4, al) * std::max(4, al); int tw = std::min(tile, std::max(16, (W + 2 * mg + al - 1) / al * al)), th = std::min(tile, std::max(16, (H + 2 * mg + al - 1) / al * al));
    load(); OrtEnv *env; must(A->CreateEnv(ORT_LOGGING_LEVEL_FATAL, "forge", &env)); must(A->DisableTelemetryEvents(env)); Net net; net.up = up; net.passes = passes; std::string err; std::vector<float> in((size_t)3 * tw * th), out; Card card; bool gpu = false;
    if (dev != "cpu") for (auto &c : gc) if (adapter >= 0 ? c.index == adapter : card.index < 0 || c.vram > card.vram) card = c;      /* the card with the most memory, not the one of the processor */
    if (card.index >= 0) for (int t : {tile, 256, passes ? 128 : 256})
    {
        if (t != tile) { if (gpu) break; if ((tw <= t && th <= t) || t > tile) continue; tw = std::min(tw, t); th = std::min(th, t); in.assign((size_t)3 * tw * th, 0); }      /* less graphics memory */
        std::string key = model.substr(model.find_last_of("/\\") + 1) + "|" + card.name + "|" + card.driver + "|" + std::to_string(tw) + "x" + std::to_string(th); int known = -1;
        if (!state.empty()) if (FILE *f = openf(state, "rb")) { char b[1024]; while (fgets(b, sizeof b, f)) { std::string l(b); while (!l.empty() && (l.back() == '\n' || l.back() == '\r')) l.pop_back(); if (l == key + "|1") known = 0; if (l == key + "|2") known = 1; } fclose(f); }
        if (known >= 0) { gpu = net.open(env, model, tw, th, card.index, known == 1, err); if (!gpu) fprintf(stderr, "%s: %s\n", card.name.c_str(), err.c_str()); }
        else
        {
            for (int c = 0; c < 3; c++) for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) in[((size_t)c * th + y) * tw + x] = (float)(.5 + .28 * sin(x * .05 * (c + 1)) * cos(y * .07) + ((x / 16 + y / 16) & 1 ? .12 : -.12) + ((x * 7919 + y * 104729 + c * 31) % 97) / 97. * .06);
            std::vector<float> ref; Net cpu; cpu.up = net.up; cpu.passes = passes; if (passes) { cpu.w = net.w = tw; cpu.h = net.h = th; cpu.seed(0, 0); net.seed(0, 0); } if (!cpu.open(env, model, tw, th, -1, false, err) || !cpu.run(in, ref, err)) die(err); cpu.close();
            for (int k = 0; k < 2 && !gpu; k++)
            {
                if (!net.open(env, model, tw, th, card.index, k == 1, err) || !net.run(in, out, err)) { fprintf(stderr, "%s: %s\n", card.name.c_str(), err.c_str()); net.close(); break; }
                double sum = 0, mx = 0; for (size_t i = 0; i < ref.size(); i++) { double d = fabs((double)out[i] - ref[i]); if (!(d < 1e9)) d = 1e9; sum += d; mx = std::max(mx, d); } sum = sum / ref.size() * 255; mx *= 255;
                gpu = sum < .5 && mx < 12; if (!gpu) { fprintf(stderr, "%s: the result differs from the processor's (mean %.2f, max %.1f of 255)\n", card.name.c_str(), sum, mx); net.close(); }
                else if (!state.empty()) if (FILE *f = openf(state, "ab")) { fprintf(f, "%s|%d\n", key.c_str(), k + 1); fclose(f); }
            }
        }
    }
    if (!gpu) { if (dev == "gpu") die("the graphics card cannot be used: " + (err.empty() ? std::string("no DirectX 12 card found") : err), 3); if (!net.open(env, model, tw, th, -1, false, err)) die(err); }
    fprintf(stderr, "[ForgeWinky] %s, tiles %dx%d, x%d\n", gpu ? card.name.c_str() : "processor", tw, th, S); fflush(stderr);

    auto xs = cut(W + 2 * mg, tw, pad, al), ys = cut(H + 2 * mg, th, pad, al); std::vector<float> acc; std::vector<std::vector<std::vector<float>>> noises(passes ? xs.size() * ys.size() : 0); if (passes) { size_t i = 0; for (auto &ty : ys) for (auto &tx : xs) { net.seed(ty.at, tx.at); noises[i++] = net.noise; } }
    if (mg) { for (auto &t : xs) { t.at -= mg; t.from = std::max(0, std::min(W, t.from - mg)); t.to = std::max(0, std::min(W, t.to - mg)); } for (auto &t : ys) { t.at -= mg; t.from = std::max(0, std::min(H, t.from - mg)); t.to = std::max(0, std::min(H, t.to - mg)); } } size_t inSize = (size_t)3 * W * H, outSize = (size_t)3 * W * S * H * S; typedef std::vector<u8> Buf; Queue<Buf> qi(2), qo(2); bool broken = false;
    std::thread rd([&] { for (;;) { Buf b(inSize); if (!readAll(b.data(), inSize)) break; qi.put(std::move(b)); } qi.stop(); });
    std::thread wr([&] { Buf b; while (qo.get(b)) if (!broken && fwrite(b.data(), 1, b.size(), stdout) != b.size()) broken = true; fflush(stdout); });
    Buf f; long long n = 0; auto t0 = std::chrono::steady_clock::now();
    while (qi.get(f))
    {
        if (broken) break; Buf o(outSize); if (blend) acc.assign(outSize, 0.f);
        size_t ti = 0;
        for (auto &ty : ys) for (auto &tx : xs)
        {
            if (passes) net.noise.swap(noises[ti]);
            parallel(th, [&](int a0, int b0) { for (int y = a0; y < b0; y++) { int sy = std::max(0, std::min(ty.at + y, H - 1)); const u8 *r = &f[(size_t)3 * sy * W]; for (int x = 0; x < tw; x++) { int sx = std::max(0, std::min(tx.at + x, W - 1)); for (int c = 0; c < 3; c++) in[((size_t)c * th + y) * tw + x] = r[sx * 3 + c] * (1.f / 255); } } });
            if (!net.run(in, out, err))
            {
                if (!gpu || dev == "gpu") die((gpu ? card.name + ": " : std::string()) + err); fprintf(stderr, "%s: %s - the processor goes on\n", card.name.c_str(), err.c_str()); fflush(stderr); gpu = false; net.close();
                if (!net.open(env, model, tw, th, -1, false, err) || !net.run(in, out, err)) die(err);
            }
            if (passes) net.noise.swap(noises[ti]); ti++;
            if (blend)
            {
                /* weight of a tile: 1 inside, a straight ramp over 2 x pad source pixels around each joint; the weights of two neighbours add up to 1 */
                auto ramp = [&](const std::vector<Span> &v, const Span &t, int x) { float w = 1, q = (x + .5f) / S; if (&t != &v.front()) w = std::min(w, (q - t.from + pad) / (2 * pad)); if (&t != &v.back()) w = std::min(w, (t.to + pad - q) / (2 * pad)); return std::max(0.f, std::min(1.f, w)); };
                const int xa = std::max(0, tx.at) * S, xb = std::min(tx.at + tw, W) * S, ya = std::max(0, ty.at) * S, yb = std::min(ty.at + th, H) * S, ox = tx.at * S, oy = ty.at * S, fw = tw * up; const float rt = (float)up / S; std::vector<float> wx(xb - xa); for (int x = xa; x < xb; x++) wx[x - xa] = ramp(xs, tx, x);
                parallel(yb - ya, [&](int a0, int b0) { for (int y = ya + a0; y < ya + b0; y++)
                {
                    float wy = ramp(ys, ty, y); if (wy <= 0) continue; float *d = &acc[(size_t)3 * y * W * S]; float ay = (y - oy) * rt; int iy = (int)ay, ny = (int)ceil(ay + rt - 1e-4f) - iy;
                    for (int c = 0; c < 3; c++)
                    {
                        const float *p = &out[(size_t)c * th * up * fw];
                        for (int x = xa; x < xb; x++)
                        {
                            float v = 0;
                            if (rt == 1) { v = p[(size_t)iy * fw + x - ox]; v = v < 0 ? 0 : v > 1 ? 1 : v; }
                            else
                            {
                                float ax = (x - ox) * rt; int ix = (int)ax, nx = (int)ceil(ax + rt - 1e-4f) - ix;      /* average over the area of the pixel */
                                for (int j = 0; j < ny; j++) { float hy = std::min(ay + rt, iy + j + 1.f) - std::max(ay, (float)(iy + j)); for (int i = 0; i < nx; i++) { float hx = std::min(ax + rt, ix + i + 1.f) - std::max(ax, (float)(ix + i)), q = p[(size_t)(iy + j) * fw + ix + i]; v += hy * hx * (q < 0 ? 0 : q > 1 ? 1 : q); } }
                                v /= rt * rt;
                            }
                            d[x * 3 + c] += wy * wx[x - xa] * v;
                        }
                    }
                } });
                continue;
            }
            if (S < 4) parallel(th * 4, [&](int a0, int b0) { for (int c = 0; c < 3; c++) { float *p = &out[((size_t)c * th * 4 + a0) * tw * 4]; for (size_t i = 0, k = (size_t)(b0 - a0) * tw * 4; i < k; i++) p[i] = p[i] < 0 ? 0 : p[i] > 1 ? 1 : p[i]; } });
            int x0 = tx.from * S, x1 = tx.to * S, y0 = ty.from * S, y1 = ty.to * S; const int fw = tw * 4;
            parallel(y1 - y0, [&](int a0, int b0) {
                for (int y = y0 + a0; y < y0 + b0; y++)
                {
                    u8 *d = &o[(size_t)3 * y * W * S]; int ly = y - ty.at * S;
                    for (int x = x0; x < x1; x++)
                    {
                        int lx = x - tx.at * S;
                        for (int c = 0; c < 3; c++)
                        {
                            const float *p = &out[(size_t)c * th * 4 * fw]; float v;
                            if (S == 4) v = p[(size_t)ly * fw + lx];
                            else if (S == 2) { const float *q = p + (size_t)ly * 2 * fw + lx * 2; v = (q[0] + q[1] + q[fw] + q[fw + 1]) * .25f; }
                            else if (S == 1) { v = 0; for (int j = 0; j < 4; j++) { const float *q = p + (size_t)(ly * 4 + j) * fw + lx * 4; v += q[0] + q[1] + q[2] + q[3]; } v *= .0625f; }
                            else { float ay = ly * 4 / 3.f, ax = lx * 4 / 3.f, s = 0; int iy = (int)ay, ix = (int)ax; for (int j = 0; j < 3; j++) { float wy = std::min(ay + 4 / 3.f, iy + j + 1.f) - std::max(ay, (float)(iy + j)); if (wy <= 1e-4f || iy + j >= th * 4) continue; for (int i = 0; i < 3; i++) { float wx = std::min(ax + 4 / 3.f, ix + i + 1.f) - std::max(ax, (float)(ix + i)); if (wx <= 1e-4f || ix + i >= fw) continue; s += wy * wx * p[(size_t)(iy + j) * fw + ix + i]; } } v = s * 9 / 16.f; }
                            v = v * 255.f + .5f; d[x * 3 + c] = v <= 0 ? 0 : v >= 255 ? 255 : (u8)v;
                        }
                    }
                }
            });
        }
        if (blend) parallel(H * S, [&](int a0, int b0) { for (size_t i = (size_t)3 * W * S * a0, e = (size_t)3 * W * S * b0; i < e; i++) { float v = acc[i] * 255.f + .5f; o[i] = v >= 255 ? 255 : (u8)v; } });
        qo.put(std::move(o)); n++;
    }
    qo.stop(); wr.join(); double s = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count(); fprintf(stderr, "[ForgeWinky] %lld frame(s), %.2f per second\n", n, s > 0 ? n / s : 0); fflush(stderr);
    std::_Exit(broken || n ? 0 : 4);      /* the reader may still wait on a pipe */
}

#ifdef _WIN32
int main()
{
    _setmode(_fileno(stdin), _O_BINARY); _setmode(_fileno(stdout), _O_BINARY); setvbuf(stdin, 0, _IOFBF, 1 << 20); int n = 0; LPWSTR *w = CommandLineToArgvW(GetCommandLineW(), &n); std::vector<std::string> a; for (int i = 0; i < n; i++) a.push_back(narrow(w[i])); return run(a);
}
#else
int main(int c, char **v) { return run(std::vector<std::string>(v, v + c)); }
#endif
