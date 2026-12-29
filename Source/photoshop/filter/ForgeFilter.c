/* FFmpeg Forge for Photoshop: the filters of the menu Filter > FFmpeg Forge. GNU GPL v3.
   This file only carries pixels: it writes the layer to a temporary folder, opens the window of FFmpeg Forge (ForgePhotoshop.exe, on this
   computer) and puts the result back into the layer. Photoshop keeps the undo, the selection and Edit > Fade. */
#include "psfilter.h"
#include <stdio.h>
#include <string.h>
static HINSTANCE self; static int wantUi; static wchar_t dir[MAX_PATH];
static const wchar_t *const STUDIO[] = { L"restore", L"cinema", L"color", L"ai", L"colorize" };

static void path(wchar_t *o, const wchar_t *name) { _snwprintf(o, MAX_PATH, L"%ls\\%ls", dir, name); o[MAX_PATH - 1] = 0; }
static void clean(void) { static const wchar_t *const F[] = { L"in.raw", L"out.raw", L"icc.bin", L"job.txt", L"error.txt", L"progress.txt", L"stop" }; wchar_t p[MAX_PATH]; for (int i = 0; i < 7; i++) { path(p, F[i]); DeleteFileW(p); } RemoveDirectoryW(dir); }
/* ForgePhotoshop.exe: its folder is written next to this filter by the setup. */
static int engine(wchar_t *exe) {
  wchar_t ini[MAX_PATH]; GetModuleFileNameW(self, ini, MAX_PATH); wchar_t *s = wcsrchr(ini, L'\\'); if (s) wcscpy(s + 1, L"FFmpegForge.txt"); FILE *f = _wfopen(ini, L"rb");
  if (f) { char b[2048]; size_t n = fread(b, 1, sizeof b - 1, f); fclose(f); b[n] = 0; char *q = b; if (n > 2 && (uint8_t)b[0] == 0xEF) q += 3; q[strcspn(q, "\r\n")] = 0; if (MultiByteToWideChar(CP_UTF8, 0, q, -1, exe, MAX_PATH) > 0 && GetFileAttributesW(exe) != INVALID_FILE_ATTRIBUTES) return 1; }
  wcscpy(exe, L"C:\\FFmpeg\\ForgePhotoshop.exe"); return GetFileAttributesW(exe) != INVALID_FILE_ATTRIBUTES;
}
static void say(FilterRecord *r, const wchar_t *t) { MessageBoxW(r->platformData ? r->platformData->hwnd : NULL, t, L"FFmpeg Forge", MB_OK | MB_ICONINFORMATION); }
static void none(FilterRecord *r) { memset(&r->inRect, 0, 8); memset(&r->outRect, 0, 8); memset(&r->maskRect, 0, 8); }

/* One band of rows. in: from Photoshop to the file; out: from the file to the layer. */
static int16_t band(FilterRecord *r, FILE *f, uint8_t *row, int y0, int y1, int planes, int bp, int in) {
  PSRect q = { (int16_t)y0, r->filterRect.left, (int16_t)y1, r->filterRect.right }; none(r); int w = q.right - q.left, n = in ? planes : 3;
  if (in) { r->inRect = q; r->inLoPlane = 0; r->inHiPlane = (int16_t)(planes - 1); } else { r->outRect = q; r->outLoPlane = 0; r->outHiPlane = 2; }
  int16_t e = r->advanceState(); if (e) return e; uint8_t *base = in ? r->inData : r->outData; int32_t rb = in ? r->inRowBytes : r->outRowBytes, cb = in ? r->inColumnBytes : r->outColumnBytes, pb = in ? r->inPlaneBytes : r->outPlaneBytes; if (!base) return -1; if (cb <= 0) cb = n * bp; if (pb <= 0) pb = bp;
  for (int y = y0; y < y1; y++, base += rb) {
    if (!in && fread(row, (size_t)w * 3 * bp, 1, f) != 1) return -1; uint8_t *d = row;
    for (int x = 0; x < w; x++) for (int c = 0; c < n; c++, d += bp) { uint8_t *p = base + (intptr_t)x * cb + (intptr_t)c * pb; if (in) { d[0] = p[0]; if (bp == 2) d[1] = p[1]; } else { p[0] = d[0]; if (bp == 2) p[1] = d[1]; } }
    if (in && fwrite(row, (size_t)w * n * bp, 1, f) != 1) return -1;
  }
  return 0;
}
/* Waits for the window of FFmpeg Forge while Photoshop keeps drawing itself. */
static DWORD wait(FilterRecord *r, HANDLE proc, int ui) {
  DWORD code = 1; int stopped = 0;
  for (;;) {
    DWORD k = MsgWaitForMultipleObjects(1, &proc, FALSE, 200, QS_ALLINPUT); if (k == WAIT_OBJECT_0 || k == WAIT_FAILED) break; MSG m;
    while (PeekMessageW(&m, NULL, 0, 0, PM_REMOVE)) { if (m.message == WM_QUIT) { PostQuitMessage((int)m.wParam); break; } if (ui && ((m.message >= WM_KEYFIRST && m.message <= WM_KEYLAST) || (m.message >= WM_MOUSEFIRST && m.message <= WM_MOUSELAST) || (m.message >= WM_NCMOUSEMOVE && m.message <= WM_NCXBUTTONDBLCLK))) continue; TranslateMessage(&m); DispatchMessageW(&m); }
    if (!ui) { wchar_t p[MAX_PATH]; int v = 0; path(p, L"progress.txt"); FILE *f = _wfopen(p, L"rb"); if (f) { if (fscanf(f, "%d", &v) == 1 && r->progressProc) r->progressProc(v, 100); fclose(f); } if (!stopped && r->abortProc && r->abortProc()) { path(p, L"stop"); f = _wfopen(p, L"wb"); if (f) fclose(f); stopped = 1; } }
  }
  GetExitCodeProcess(proc, &code); return stopped ? 1 : code;
}
static int16_t start(FilterRecord *r, int k) {
  wchar_t exe[MAX_PATH], p[MAX_PATH], t[MAX_PATH], host[MAX_PATH]; int ui = wantUi; wantUi = 0; int16_t e = 0; FILE *f; if (!r->advanceState) { say(r, L"This program cannot run this filter."); return errCancel; }
  if (r->imageMode != modeRGB && r->imageMode != modeRGB48) { say(r, L"The picture must be in RGB, 8 or 16 bits (Image > Mode)."); return errCancel; }
  if (!engine(exe)) { say(r, L"FFmpeg Forge was not found. Start ForgePhotoshop.exe from the archive of the filter once: it installs the link again."); return errCancel; }
  int bp = r->depth == 16 || r->imageMode == modeRGB48 ? 2 : 1, w = r->filterRect.right - r->filterRect.left, h = r->filterRect.bottom - r->filterRect.top; if (w < 1 || h < 1) return errCancel;
  int alpha = r->inLayerPlanes == 3 && r->inTransparencyMask > 0, planes = alpha ? 4 : 3;
  GetTempPathW(MAX_PATH, t); _snwprintf(dir, MAX_PATH, L"%lsForgeFilter-%lu-%lu", t, GetCurrentProcessId(), GetTickCount()); CreateDirectoryW(dir, NULL); uint8_t *row = malloc((size_t)w * 4 * bp); if (!row) return errCancel;
  r->inputRate = r->maskRate = 0x10000; r->inputPadding = r->outputPadding = r->maskPadding = 0; if (r->supportsAlternateLayouts) r->wantLayout = 1; if (r->supportsAbsolute) r->wantsAbsolute = 0;
  path(p, L"in.raw"); f = _wfopen(p, L"wb"); if (!f) e = -1; else { setvbuf(f, NULL, _IOFBF, 1 << 20); for (int y = r->filterRect.top; y < r->filterRect.bottom && !e; y += 256) { int y1 = min(y + 256, r->filterRect.bottom); e = band(r, f, row, y, y1, planes, bp, 1); if (!ui && r->progressProc) r->progressProc(y1 - r->filterRect.top, h * 20); } if (fclose(f)) e = e ? e : -1; }
  if (!e && r->canUseICCProfiles && r->iccProfileData && r->iccProfileSize > 0 && r->handleProcs) { char *d = r->handleProcs->lock(r->iccProfileData, 0); if (d) { path(p, L"icc.bin"); f = _wfopen(p, L"wb"); if (f) { fwrite(d, r->iccProfileSize, 1, f); fclose(f); } r->handleProcs->unlock(r->iccProfileData); } }
  if (!e) {
    HWND own = r->platformData ? r->platformData->hwnd : NULL; if (own) own = GetAncestor(own, GA_ROOT); GetModuleFileNameW(NULL, host, MAX_PATH); char h8[MAX_PATH * 3]; WideCharToMultiByte(CP_UTF8, 0, host, -1, h8, sizeof h8, NULL, NULL);
    path(p, L"job.txt"); f = _wfopen(p, L"wb"); if (f) { fprintf(f, "studio=%ls\nw=%d\nh=%d\nplanes=%d\ndepth=%d\nui=%d\nowner=%lld\nselection=%d\nres=%d\nhost=%s\n", STUDIO[k], w, h, planes, bp * 8, ui, (long long)(intptr_t)own, r->haveMask ? 1 : 0, (int)(r->imageHRes >> 16), h8); fclose(f); }
    wchar_t cmd[MAX_PATH * 2 + 32], cwd[MAX_PATH]; _snwprintf(cmd, MAX_PATH * 2 + 32, L"\"%ls\" --filter \"%ls\"", exe, dir); wcscpy(cwd, exe); *wcsrchr(cwd, L'\\') = 0; STARTUPINFOW si = { sizeof si }; PROCESS_INFORMATION pi;
    if (!CreateProcessW(exe, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, cwd, &si, &pi)) { say(r, L"ForgePhotoshop.exe could not be started."); e = errCancel; }
    else { AllowSetForegroundWindow(pi.dwProcessId); DWORD c = wait(r, pi.hProcess, ui); CloseHandle(pi.hThread); CloseHandle(pi.hProcess); if (own) { EnableWindow(own, TRUE); SetForegroundWindow(own); }
      if (c == 0) { path(p, L"out.raw"); f = _wfopen(p, L"rb"); if (!f) e = errCancel;      /* nothing was written: the layer stays as it is */
        else { setvbuf(f, NULL, _IOFBF, 1 << 20); for (int y = r->filterRect.top; y < r->filterRect.bottom && !e; y += 256) { int y1 = min(y + 256, r->filterRect.bottom); e = band(r, f, row, y, y1, planes, bp, 0); if (r->progressProc) r->progressProc(y1 - r->filterRect.top, h); } fclose(f); } }
      else { if (c != 1) { char b[1500]; wchar_t m[1500] = L"FFmpeg Forge stopped. Your layer was not changed."; path(p, L"error.txt"); f = _wfopen(p, L"rb"); if (f) { size_t n = fread(b, 1, sizeof b - 1, f); fclose(f); b[n] = 0; if (n) MultiByteToWideChar(CP_UTF8, 0, b, -1, m, 1500); m[1499] = 0; } say(r, m); } e = errCancel; } }
  }
  free(row); clean(); none(r); if (e == -1) { say(r, L"The pixels could not be exchanged with Photoshop. Check the free space of the disk."); e = errCancel; } return e;
}
static void run(int16_t sel, void *rec, intptr_t *data, int16_t *result, int k) {
  FilterRecord *r = rec; (void)data; *result = 0;
  switch (sel) {
    case selAbout: if (k == 0) MessageBoxW(NULL, L"FFmpeg Forge for Photoshop 2.1\n\nRestoration Studio 3.0, Colorization ECCV16, HDR & Cinema Studio, Color Studio, AI Models.\nGNU GPL v3", L"FFmpeg Forge", MB_OK | MB_ICONINFORMATION); break;
    case selParameters: wantUi = 1; break;                  /* not sent by "Last filter": the last settings are used, without the window */
    case selPrepare: r->bufferSpace = 0; if (r->maxSpace > 200000000) r->maxSpace = 200000000; break;
    case selStart: *result = start(r, k); break;
    case selContinue: none(r); break;
  }
}
#define ENTRY(name, k) __declspec(dllexport) void name(int16_t s, void *r, intptr_t *d, int16_t *e) { run(s, r, d, e, k); }
ENTRY(ForgeRestoration, 0) ENTRY(ForgeCinema, 1) ENTRY(ForgeColor, 2) ENTRY(ForgeModels, 3) ENTRY(ForgeColorization, 4)
BOOL WINAPI DllMain(HINSTANCE h, DWORD why, LPVOID x) { (void)x; if (why == DLL_PROCESS_ATTACH) { self = h; DisableThreadLibraryCalls(h); } return TRUE; }
