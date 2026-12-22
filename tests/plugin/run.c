/* run FOLDER: block.bin and expected.txt written by SensorPlus.Tests, read by the plugin's own code. */
#include "../../src/plugin/SensorPlus.c"
#include <math.h>
BYTE* g_block;
int64_t g_later;
static const wchar_t *g_sensor, *g_value;
static int g_logs, g_failed;
static LPCWSTR Read(void* rm, LPCWSTR option, LPCWSTR def, BOOL r)
{
    (void)rm; (void)r;
    if (!lstrcmpiW(option, L"Sensor")) return (LPCWSTR)g_sensor;
    if (!lstrcmpiW(option, L"Value") && g_value) return (LPCWSTR)g_value;
    return def;
}
static void Log(void* rm, int level, LPCWSTR m) { (void)rm; (void)level; (void)m; g_logs++; }
FARPROC GetProcAddress(HMODULE m, const char* n) { (void)m; return !strcmp(n, "RmLog") ? (FARPROC)Log : (FARPROC)Read; }
static void Check(const char* what, int ok) { printf("%s  %s\n", ok ? "ok  " : "FAIL", what); g_failed += !ok; }
static double Get(const wchar_t* sensor, const wchar_t* value, WCHAR* text)
{
    void* d; double max = 0, v; LPCWSTR s;
    g_sensor = sensor; g_value = value;
    Initialize(&d, NULL); Reload(d, NULL, &max); v = Update(d); s = GetString(d);
    text[0] = 0; if (s) lstrcpynW(text, s, 64);
    Finalize(d); return v;
}
int main(int c, char** a)
{
    char p[512]; WCHAR t[64]; double want = 0; long n; FILE* f; (void)c;
    snprintf(p, sizeof p, "%s/expected.txt", a[1]); f = fopen(p, "r"); if (fscanf(f, "%lf", &want) != 1) return 2; fclose(f);
    snprintf(p, sizeof p, "%s/block.bin", a[1]); f = fopen(p, "rb"); fseek(f, 0, SEEK_END); n = ftell(f); rewind(f);
    g_block = malloc(n); if (fread(g_block, 1, n, f) != (size_t)n) return 2; fclose(f);
    Check("by id", fabs(Get(L"/amdcpu/0/temperature/2", L"Current", t) - want) < 1e-9 && !t[0]);
    Check("by the user's name, accents included", fabs(Get(L"Processore \u00e8 \u20ac", NULL, t) - want) < 1e-9);
    Get(L"/amdcpu/0/temperature/2", L"Unit", t); Check("unit", !lstrcmpiW(t, (LPCWSTR)L"\u00b0C"));
    Get(L"/amdcpu/0/temperature/2", L"Hardware", t); Check("hardware", !lstrcmpiW(t, (LPCWSTR)L"AMD Ryzen 9 9900X"));
    Check("min <= value <= max", Get(L"/amdcpu/0/temperature/2", L"Min", t) <= want && Get(L"/amdcpu/0/temperature/2", L"Max", t) >= want);
    Check("unknown sensor: 0", Get(L"nothing", L"Current", t) == 0);
    g_logs = 0; Get(L"/amdcpu/0/temperature/2", L"Wrong", t); Check("wrong Value: logged", g_logs == 1);
    ((Header*)g_block)->sequence = 1; Check("block being written: 0, no hang", Get(L"/amdcpu/0/temperature/2", L"Current", t) == 0);
    ((Header*)g_block)->sequence = 2; g_later = 31000; Check("Sensor Plus stopped for 31 s: 0", Get(L"/amdcpu/0/temperature/2", L"Current", t) == 0);
    g_later = 0; g_block = NULL; Check("Sensor Plus closed: 0", Get(L"/amdcpu/0/temperature/2", L"Current", t) == 0);
    puts(g_failed ? "failed" : "all passed"); return g_failed;
}
