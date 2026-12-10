// Host-side stand-in for the few GDI/Win32 names render.cpp uses (test harness only).
#pragma once
#include <cstdint>
#include <cstddef>
typedef uint32_t DWORD; typedef int32_t LONG; typedef unsigned int UINT; typedef int32_t HRESULT; typedef int BOOL;
typedef void* HDC; typedef void* HBITMAP; typedef void* HFONT; typedef void* HGDIOBJ;
#define TRUE 1
#define FALSE 0
#define SUCCEEDED(h) ((h) >= 0)
#define FAILED(h) ((h) < 0)
struct BITMAPINFOHEADER { DWORD biSize; LONG biWidth, biHeight; uint16_t biPlanes, biBitCount; DWORD biCompression, biSizeImage; LONG biXPelsPerMeter, biYPelsPerMeter; DWORD biClrUsed, biClrImportant; };
struct BITMAPINFO { BITMAPINFOHEADER bmiHeader; };
struct ABC { int abcA; unsigned abcB; int abcC; };
struct SIZE { LONG cx, cy; };
enum { BI_RGB = 0, DIB_RGB_COLORS = 0, FW_NORMAL = 400, DEFAULT_CHARSET = 1, OUT_TT_PRECIS = 4, CLIP_DEFAULT_PRECIS = 0, ANTIALIASED_QUALITY = 4, DEFAULT_PITCH = 0, FF_DONTCARE = 0, TRANSPARENT = 1 };
#define RGB(r, g, b) ((DWORD)(r) | ((DWORD)(g) << 8) | ((DWORD)(b) << 16))
static char g_dibStorage[1];
inline HDC CreateCompatibleDC(void*) { return (HDC)1; }
inline HBITMAP CreateDIBSection(HDC, const BITMAPINFO* bi, UINT, void** bits, void*, DWORD) {
    static void* mem = nullptr; if (!mem) mem = ::operator new((size_t)bi->bmiHeader.biWidth * (size_t)(bi->bmiHeader.biHeight < 0 ? -bi->bmiHeader.biHeight : bi->bmiHeader.biHeight) * 4);
    *bits = mem; return (HBITMAP)2; }
inline HGDIOBJ SelectObject(HDC, HGDIOBJ o) { return o; }
inline HFONT CreateFontW(int, int, int, int, int, DWORD, DWORD, DWORD, DWORD, DWORD, DWORD, DWORD, DWORD, const wchar_t*) { return (HFONT)3; }
inline int SetBkMode(HDC, int) { return 0; }
inline DWORD SetTextColor(HDC, DWORD) { return 0; }
inline BOOL TextOutW(HDC, int, int, const wchar_t*, int) { return TRUE; }
// Segoe UI-like advances at 24 px so layout/truncation in the preview is realistic.
inline BOOL GetCharABCWidthsW(HDC, UINT a, UINT, ABC* abc) {
    int w = 13; const char c = (char)a;
    if (c == ' ') w = 7; else if (c == 'i' || c == 'l' || c == '.' || c == ',' || c == '|' || c == '!' || c == '\'' || c == ':') w = 6;
    else if (c == 'm' || c == 'w' || c == 'M' || c == 'W') w = 20; else if (c >= 'A' && c <= 'Z') w = 15; else if (c == 'f' || c == 't' || c == 'r' || c == 'j') w = 9;
    abc->abcA = 0; abc->abcB = (unsigned)w; abc->abcC = 0; return TRUE; }
inline BOOL GetTextExtentPoint32W(HDC, const wchar_t*, int, SIZE* s) { s->cx = 13; s->cy = 24; return TRUE; }
inline BOOL GdiFlush() { return TRUE; }
inline BOOL DeleteObject(HGDIOBJ) { return TRUE; }
inline BOOL DeleteDC(HDC) { return TRUE; }
