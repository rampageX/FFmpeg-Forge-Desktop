/* ForgeNet - FFmpeg Forge for Photoshop: runs the networks of the filter (ONNX files of its folder) with ONNX Runtime (Microsoft, MIT):
 * DirectML on any DirectX 12 graphics card, else the processor. It stays open while the window is open.
 *
 * ForgeNet [-device auto|cpu]      stdin / stdout, little endian 32-bit integers and floats:
 *   request : 'FN01', length of the model name, name, number of inputs, for each: number of dimensions, dimensions, values
 *   answer  : 0, number of dimensions, dimensions, values      or 1, length of the message, message
 * The first time a network runs on a card, its result is compared with the processor's: if they differ, the processor is used.
 * License: GPL-3.0-or-later (FFmpeg Forge). */
#include "onnxruntime_c_api.h"
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <string>
#include <vector>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dxgi.h>
#include <fcntl.h>
#include <io.h>
#else
#include <dlfcn.h>
#include <unistd.h>
#endif
static const OrtApi *A; static void *lib; static std::string dir, device = "auto";
static bool ok(OrtStatus *s, std::string &e) { if (!s) return true; e = A->GetErrorMessage(s); A->ReleaseStatus(s); return false; }
#ifdef _WIN32
static std::wstring wide(const std::string &s) { int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, 0, 0); std::wstring w(n ? n - 1 : 0, 0); if (n) MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, &w[0], n); return w; }
static std::string narrow(const wchar_t *w) { int n = WideCharToMultiByte(CP_UTF8, 0, w, -1, 0, 0, 0, 0); std::string s(n ? n - 1 : 0, 0); if (n) WideCharToMultiByte(CP_UTF8, 0, w, -1, &s[0], n, 0, 0); return s; }
static void *sym(const char *n) { return (void *)GetProcAddress((HMODULE)lib, n); }
static FILE *fo(const std::string &p, const char *m) { return _wfopen(wide(p).c_str(), wide(m).c_str()); }
#else
static std::string wide(const std::string &s) { return s; }
static void *sym(const char *n) { return dlsym(lib, n); }
static FILE *fo(const std::string &p, const char *m) { return fopen(p.c_str(), m); }
#endif
static int card = -1; static unsigned long long vram = 0; static std::string cardName = "processor", cardKey;
static void findCard()
{
#ifdef _WIN32
    HMODULE d = LoadLibraryExW(L"dxgi.dll", 0, LOAD_LIBRARY_SEARCH_SYSTEM32); if (!d) return; typedef HRESULT(WINAPI * F)(REFIID, void **); F f = (F)(void *)GetProcAddress(d, "CreateDXGIFactory1"); IDXGIFactory1 *fac = 0;
    static const GUID iid = {0x770aae78, 0xf26f, 0x4dba, {0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87}}, dev = {0x54ec77fa, 0x1377, 0x44e6, {0x8c, 0x32, 0x88, 0xfd, 0x5f, 0x44, 0xc8, 0x4c}}; if (!f || FAILED(f(iid, (void **)&fac))) return; IDXGIAdapter1 *a = 0; SIZE_T best = 0;
    for (UINT i = 0; fac->EnumAdapters1(i, &a) == S_OK; i++) { DXGI_ADAPTER_DESC1 x; if (SUCCEEDED(a->GetDesc1(&x)) && !(x.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) && (card < 0 || x.DedicatedVideoMemory > best)) { best = x.DedicatedVideoMemory; vram = best; card = (int)i; cardName = narrow(x.Description); LARGE_INTEGER v; v.QuadPart = 0; a->CheckInterfaceSupport(dev, &v); cardKey = cardName + "|" + std::to_string(v.QuadPart); } a->Release(); }
    fac->Release();
#endif
}
struct In { std::string name; std::vector<int64_t> dim; std::vector<float> v; };
struct Net { OrtSession *s = 0; std::vector<std::string> in; std::string out; int mode = 0; /* 0 processor, 1 card, 2 card without fusion */ };
static OrtEnv *env; static OrtMemoryInfo *mi; static std::map<std::string, Net> nets;
static bool open(const std::string &m, int mode, Net &n, std::string &e)
{
    OrtSessionOptions *o = 0; if (!ok(A->CreateSessionOptions(&o), e)) return false; A->SetSessionGraphOptimizationLevel(o, ORT_ENABLE_ALL); A->SetSessionLogSeverityLevel(o, 4); bool g = true; if (!mode) { A->DisableCpuMemArena(o); A->DisableMemPattern(o); }
#ifdef _WIN32
    if (mode) { A->DisableMemPattern(o); A->SetSessionExecutionMode(o, ORT_SEQUENTIAL); if (mode == 2) A->AddSessionConfigEntry(o, "ep.dml.disable_graph_fusion", "1"); typedef OrtStatus *(ORT_API_CALL * F)(OrtSessionOptions *, int); F f = (F)sym("OrtSessionOptionsAppendExecutionProvider_DML"); if (!f) { e = "DirectML is missing"; g = false; } else g = ok(f(o, card), e); }
#endif
    if (g) g = ok(A->CreateSession(env, wide(dir + "/" + m + ".onnx").c_str(), o, &n.s), e); A->ReleaseSessionOptions(o); if (!g) return false; n.mode = mode; n.in.clear(); OrtAllocator *al; A->GetAllocatorWithDefaultOptions(&al); size_t c = 0; A->SessionGetInputCount(n.s, &c); char *t;
    for (size_t i = 0; i < c; i++) { A->SessionGetInputName(n.s, i, al, &t); n.in.push_back(t); al->Free(al, t); } A->SessionGetOutputName(n.s, 0, al, &t); n.out = t; al->Free(al, t); return true;
}
static bool run(Net &n, std::vector<In> &q, std::vector<int64_t> &dim, std::vector<float> &r, std::string &e)
{
    if (q.size() != n.in.size()) { e = "wrong number of inputs"; return false; } std::vector<OrtValue *> v(q.size(), 0); std::vector<const char *> nm; bool g = true;
    for (size_t i = 0; i < q.size() && g; i++) { nm.push_back(n.in[i].c_str()); g = ok(A->CreateTensorWithDataAsOrtValue(mi, q[i].v.data(), q[i].v.size() * 4, q[i].dim.data(), q[i].dim.size(), ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &v[i]), e); }
    OrtValue *o = 0; const char *on = n.out.c_str(); if (g) g = ok(A->Run(n.s, 0, nm.data(), (const OrtValue *const *)v.data(), v.size(), &on, 1, &o), e);
    if (g) { OrtTensorTypeAndShapeInfo *t; A->GetTensorTypeAndShape(o, &t); size_t d, c; A->GetDimensionsCount(t, &d); dim.resize(d); A->GetDimensions(t, dim.data(), d); A->GetTensorShapeElementCount(t, &c); A->ReleaseTensorTypeAndShapeInfo(t); float *p; g = ok(A->GetTensorMutableData(o, (void **)&p), e); if (g) r.assign(p, p + c); }
    if (o) A->ReleaseValue(o); for (auto x : v) if (x) A->ReleaseValue(x); return g;
}
static int known(const std::string &k) { int r = -1; if (FILE *f = fo(dir + "/cards.txt", "rb")) { char b[1024]; while (fgets(b, sizeof b, f)) { std::string l(b); while (!l.empty() && (l.back() == '\n' || l.back() == '\r')) l.pop_back(); size_t p = l.rfind('='); if (p != std::string::npos && l.substr(0, p) == k) r = atoi(l.c_str() + p + 1); } fclose(f); } return r; }
static void learn(const std::string &k, int m) { if (FILE *f = fo(dir + "/cards.txt", "ab")) { fprintf(f, "%s=%d\n", k.c_str(), m); fclose(f); } }
static bool answer(const std::string &m, std::vector<In> &q, std::vector<int64_t> &dim, std::vector<float> &r, std::string &e)
{
    /* on the processor, or on a card with little memory, one network at a time */
    if (!nets.count(m)) for (auto i = nets.begin(); i != nets.end();) if (!i->second.mode || vram < 7000000000ull) { A->ReleaseSession(i->second.s); i = nets.erase(i); } else ++i;
    auto it = nets.find(m); if (it != nets.end()) { if (run(it->second, q, dim, r, e)) return true; if (!it->second.mode) return false; fprintf(stderr, "%s: %s - the processor goes on\n", m.c_str(), e.c_str()); A->ReleaseSession(it->second.s); nets.erase(it); card = -1; }
    if (card >= 0 && device != "cpu")
    {
        std::string key = m + "|" + cardKey; int k = known(key); Net n;
        if (k > 0) { if (open(m, k, n, e) && run(n, q, dim, r, e)) { nets[m] = n; return true; } if (n.s) A->ReleaseSession(n.s); }
        else if (k < 0)
        {
            Net c; std::vector<float> ref; if (!open(m, 0, c, e) || !run(c, q, dim, ref, e)) return false; double lo = 1e30, hi = -1e30; for (float x : ref) { lo = std::min(lo, (double)x); hi = std::max(hi, (double)x); } double R = std::max(1e-3, hi - lo);
            for (int mode = 1; mode <= 2; mode++)
            {
                Net t; std::string e2; if (!open(m, mode, t, e2) || !run(t, q, dim, r, e2)) { fprintf(stderr, "%s on %s: %s\n", m.c_str(), cardName.c_str(), e2.c_str()); if (t.s) A->ReleaseSession(t.s); continue; }
                double s = 0; for (size_t i = 0; i < ref.size(); i++) { double d = fabs((double)r[i] - ref[i]); s += d < 1e9 ? d : 1e9; } s /= ref.size() * R; if (s < .004) { learn(key, mode); A->ReleaseSession(c.s); nets[m] = t; return true; } fprintf(stderr, "%s on %s: the result differs from the processor's (%.4f)\n", m.c_str(), cardName.c_str(), s); A->ReleaseSession(t.s);
            }
            learn(key, 0); r = ref; nets[m] = c; return true;
        }
    }
    Net n; if (!open(m, 0, n, e)) return false; nets[m] = n; return run(nets[m], q, dim, r, e);
}
static bool rd(void *p, size_t n) { char *c = (char *)p; while (n) { size_t k = fread(c, 1, n, stdin); if (!k) return false; c += k; n -= k; } return true; }
static void wr(const void *p, size_t n) { if (fwrite(p, 1, n, stdout) != n) std::_Exit(0); }
int main(int c, char **a)
{
    for (int i = 1; i + 1 < c; i++) if (!strcmp(a[i], "-device")) device = a[i + 1]; std::string why;
#ifdef _WIN32
    _setmode(_fileno(stdin), _O_BINARY); _setmode(_fileno(stdout), _O_BINARY); wchar_t b[4096]; DWORD n = GetModuleFileNameW(0, b, 4096); std::wstring p(b, n); p = p.substr(0, p.find_last_of(L"\\/")); dir = narrow(p.c_str());
    for (std::wstring q : {p + L"\\onnxruntime.dll", p.substr(0, p.find_last_of(L"\\/")) + L"\\winky\\onnxruntime.dll"}) if (!lib) lib = (void *)LoadLibraryExW(q.c_str(), 0, LOAD_WITH_ALTERED_SEARCH_PATH); if (!lib) why = "onnxruntime.dll could not be loaded (error " + std::to_string(GetLastError()) + "): the folder winky of FFmpeg Forge is needed.";
#else
    char b[4096]; ssize_t n = readlink("/proc/self/exe", b, sizeof b - 1); b[n > 0 ? n : 0] = 0; dir = b; dir = dir.substr(0, dir.find_last_of('/')); for (std::string q : {dir + "/libonnxruntime.so.1", dir + "/../winky/libonnxruntime.so.1"}) if (!lib) lib = dlopen(q.c_str(), RTLD_NOW); if (!lib) why = "ONNX Runtime could not be loaded";
#endif
    setvbuf(stdin, 0, _IOFBF, 1 << 20); setvbuf(stdout, 0, _IOFBF, 1 << 20);
    if (lib) { const OrtApiBase *(ORT_API_CALL * g)() = (const OrtApiBase *(ORT_API_CALL *)())sym("OrtGetApiBase"); A = g ? g()->GetApi(18) : 0; if (!A) why = "this ONNX Runtime is too old"; else if (!ok(A->CreateEnv(ORT_LOGGING_LEVEL_FATAL, "forge", &env), why) || !ok(A->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &mi), why)) A = 0; else { A->DisableTelemetryEvents(env); findCard(); } }
    for (;;)
    {
        char mg[4]; int32_t k; if (!rd(mg, 4) || memcmp(mg, "FN01", 4) || !rd(&k, 4) || k < 1 || k > 60) break; std::string m(k, 0), e = why; rd(&m[0], k); int32_t ni; if (!rd(&ni, 4) || ni < 1 || ni > 4) break; std::vector<In> q(ni); bool good = true;
        for (auto &x : q) { int32_t d; if (!rd(&d, 4) || d < 1 || d > 5) { good = false; break; } size_t t = 1; for (int i = 0; i < d; i++) { int32_t z; if (!rd(&z, 4) || z < 1 || z > 100000) { good = false; break; } x.dim.push_back(z); t *= z; } if (!good || t > 100000000) { good = false; break; } x.v.resize(t); if (!rd(x.v.data(), t * 4)) { good = false; break; } } if (!good) break;
        for (char ch : m) if (!isalnum((unsigned char)ch)) { e = "bad name"; } std::vector<int64_t> dim; std::vector<float> r; bool y = e.empty() && answer(m, q, dim, r, e);
        if (y) { int32_t z = 0; wr(&z, 4); z = (int32_t)dim.size(); wr(&z, 4); for (auto d : dim) { z = (int32_t)d; wr(&z, 4); } wr(r.data(), r.size() * 4); } else { if (e.empty()) e = "unknown error"; int32_t z = 1; wr(&z, 4); z = (int32_t)e.size(); wr(&z, 4); wr(e.data(), e.size()); } fflush(stdout);
        fprintf(stderr, "[ForgeNet] %s %s\n", m.c_str(), nets.count(m) && nets[m].mode ? cardName.c_str() : "processor"); fflush(stderr);
    }
    std::_Exit(0);
}
