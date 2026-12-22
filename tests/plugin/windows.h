/* Just enough of Windows to run SensorPlus.c on Linux: the mapping is a file read in memory (gcc -fshort-wchar). */
#pragma once
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#define __stdcall
#define __declspec(x)
#define WINAPI
#define TRUE 1
#define FALSE 0
#define DLL_PROCESS_ATTACH 1
#define HEAP_ZERO_MEMORY 8
#define FILE_MAP_READ 4
#define MemoryBarrier() __sync_synchronize()
#define CopyMemory memcpy
typedef uint16_t WCHAR;
typedef const WCHAR* LPCWSTR;
typedef int BOOL;
typedef unsigned char BYTE;
typedef uint32_t DWORD;
typedef void *HANDLE, *HMODULE, *HINSTANCE, *LPVOID;
typedef size_t SIZE_T;
typedef void (*FARPROC)(void);
typedef struct { DWORD dwLowDateTime, dwHighDateTime; } FILETIME;
typedef union { struct { DWORD LowPart, HighPart; }; uint64_t QuadPart; } ULARGE_INTEGER;
extern BYTE* g_block;
extern int64_t g_later;
FARPROC GetProcAddress(HMODULE m, const char* name);
static inline HMODULE GetModuleHandleW(LPCWSTR n) { (void)n; return (HMODULE)1; }
static inline HANDLE GetProcessHeap(void) { return NULL; }
static inline void* HeapAlloc(HANDLE h, DWORD f, SIZE_T n) { (void)h; (void)f; return calloc(1, n); }
static inline BOOL HeapFree(HANDLE h, DWORD f, void* p) { (void)h; (void)f; free(p); return 1; }
static inline HANDLE OpenFileMappingW(DWORD a, BOOL i, LPCWSTR n) { (void)a; (void)i; (void)n; return g_block; }
static inline void* MapViewOfFile(HANDLE h, DWORD a, DWORD x, DWORD y, SIZE_T n) { (void)a; (void)x; (void)y; (void)n; return h; }
static inline BOOL UnmapViewOfFile(const void* p) { (void)p; return 1; }
static inline BOOL CloseHandle(HANDLE h) { (void)h; return 1; }
static inline void Sleep(DWORD ms) { (void)ms; }
static inline void DisableThreadLibraryCalls(HINSTANCE m) { (void)m; }
static inline void lstrcpynW(WCHAR* d, LPCWSTR s, int n) { int i = 0; for (; i < n - 1 && s[i]; i++) d[i] = s[i]; d[i] = 0; }
static inline int lstrcmpiW(LPCWSTR a, LPCWSTR b)
{
    for (;; a++, b++)
    {
        WCHAR x = *a >= 'A' && *a <= 'Z' ? *a + 32 : *a, y = *b >= 'A' && *b <= 'Z' ? *b + 32 : *b;
        if (x != y) return x < y ? -1 : 1;
        if (!x) return 0;
    }
}
static inline void GetSystemTimeAsFileTime(FILETIME* f)
{
    struct timespec t;
    clock_gettime(CLOCK_REALTIME, &t);
    uint64_t v = ((uint64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000 + 11644473600000ULL + g_later) * 10000;
    f->dwLowDateTime = (DWORD)v;
    f->dwHighDateTime = (DWORD)(v >> 32);
}
