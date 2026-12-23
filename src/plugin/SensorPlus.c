/* Sensor Plus - Rainmeter plugin. Reads the shared memory published by Sensor Plus.
 * Layout: src/SensorPlus.Core/PluginLayout.cs (keep the two in step).
 *
 * [Measure]
 * Measure=Plugin
 * Plugin=SensorPlus
 * Sensor=/amdcpu/0/temperature/2      id of the sensor, or its name in Sensor Plus
 * Hardware=...                        optional, tells apart sensors with the same name
 * Value=Current | Min | Max | Name | Hardware | Unit | Alarm
 */
#define WIN32_LEAN_AND_MEAN
#define UNICODE
#include <windows.h>
#include <stdint.h>

#define EXPORT __declspec(dllexport)
#define MAP_NAME L"SensorPlus_Data_v1"
#define MAGIC 0x534C5053u
#define CAPACITY 1024u
#define STALE_MS 30000
#define ID_CHARS 128
#define NAME_CHARS 64
#define UNIT_CHARS 16

#pragma pack(push, 1)
typedef struct
{
    uint32_t magic;
    uint32_t version;
    volatile uint32_t sequence;
    uint32_t count;
    uint32_t entrySize;
    uint32_t unused;
    int64_t unixMs;
} Header;

typedef struct
{
    WCHAR id[ID_CHARS];
    WCHAR name[NAME_CHARS];
    WCHAR hardware[NAME_CHARS];
    WCHAR unit[UNIT_CHARS];
    double value;
    double min;
    double max;
    uint32_t kind;
    uint32_t flags;
} Entry;
#pragma pack(pop)

typedef char HeaderSizeCheck[sizeof(Header) == 32 ? 1 : -1];
typedef char EntrySizeCheck[sizeof(Entry) == 576 ? 1 : -1];

enum Wanted { CURRENT, MINIMUM, MAXIMUM, ALARM, NAME, HARDWARE, UNIT };

typedef struct
{
    WCHAR sensor[ID_CHARS];
    WCHAR hardware[NAME_CHARS];
    enum Wanted wanted;
    WCHAR text[NAME_CHARS];
    uint32_t place; /* where the sensor was the last time: it is nearly always still there */
} Measure;

typedef LPCWSTR(__stdcall* ReadStringFn)(void* rm, LPCWSTR option, LPCWSTR def, BOOL replace);
typedef void(__stdcall* LogFn)(void* rm, int level, LPCWSTR message);

static FARPROC FromRainmeter(const char* name)
{
    HMODULE m = GetModuleHandleW(L"Rainmeter.dll");
    return m ? GetProcAddress(m, name) : NULL;
}

EXPORT void Initialize(void** data, void* rm)
{
    (void)rm;
    *data = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(Measure));
}

EXPORT void Reload(void* data, void* rm, double* maxValue)
{
    Measure* m = (Measure*)data;
    ReadStringFn read = (ReadStringFn)(void*)FromRainmeter("RmReadString");
    LogFn log = (LogFn)(void*)FromRainmeter("RmLog");
    LPCWSTR v;
    (void)maxValue;
    if (!m || !read)
    {
        return;
    }
    /* each string is copied before the next call: Rainmeter reuses its buffer */
    lstrcpynW(m->sensor, read(rm, L"Sensor", L"", TRUE), ID_CHARS);
    lstrcpynW(m->hardware, read(rm, L"Hardware", L"", TRUE), NAME_CHARS);
    v = read(rm, L"Value", L"Current", TRUE);
    m->wanted = CURRENT;
    if (!lstrcmpiW(v, L"Min")) m->wanted = MINIMUM;
    else if (!lstrcmpiW(v, L"Max")) m->wanted = MAXIMUM;
    else if (!lstrcmpiW(v, L"Alarm")) m->wanted = ALARM;
    else if (!lstrcmpiW(v, L"Name")) m->wanted = NAME;
    else if (!lstrcmpiW(v, L"Hardware")) m->wanted = HARDWARE;
    else if (!lstrcmpiW(v, L"Unit")) m->wanted = UNIT;
    else if (lstrcmpiW(v, L"Current") && log)
    {
        log(rm, 1, L"SensorPlus: Value is not valid (Current, Min, Max, Alarm, Name, Hardware, Unit)");
    }
    if (!m->sensor[0] && log)
    {
        log(rm, 1, L"SensorPlus: Sensor is missing");
    }
}

static int64_t NowUnixMs(void)
{
    FILETIME f;
    ULARGE_INTEGER u;
    GetSystemTimeAsFileTime(&f);
    u.LowPart = f.dwLowDateTime;
    u.HighPart = f.dwHighDateTime;
    return (int64_t)(u.QuadPart / 10000ULL) - 11644473600000LL;
}

static BOOL Matches(const Measure* m, const Entry* e)
{
    if (m->sensor[0] == L'/')
    {
        return !lstrcmpiW(m->sensor, e->id);
    }
    return !lstrcmpiW(m->sensor, e->name) && (!m->hardware[0] || !lstrcmpiW(m->hardware, e->hardware));
}

/* TRUE with a whole entry in *out; FALSE if Sensor Plus is closed, stopped, or has no such sensor. */
static BOOL Find(Measure* m, Entry* out)
{
    BOOL found = FALSE;
    int attempt;
    HANDLE h = OpenFileMappingW(FILE_MAP_READ, FALSE, MAP_NAME);
    const BYTE* view;
    if (!h)
    {
        return FALSE;
    }
    view = (const BYTE*)MapViewOfFile(h, FILE_MAP_READ, 0, 0, 0);
    if (view)
    {
        const Header* head = (const Header*)view;
        for (attempt = 0; attempt < 5; attempt++)
        {
            uint32_t before = head->sequence;
            uint32_t i;
            uint32_t n;
            uint32_t k;
            const uint32_t place = m->place;
            BOOL known;
            int64_t written;
            found = FALSE;
            if (before & 1u)
            {
                Sleep(1);
                continue;
            }
            MemoryBarrier();
            n = head->count;
            written = head->unixMs;
            if (head->magic != MAGIC || head->version != 1 || head->entrySize != sizeof(Entry) || n > CAPACITY)
            {
                n = 0;
            }
            known = m->place < n;
            for (k = 0; k < n + (known ? 1u : 0u); k++)
            {
                /* the known place first, then all of them from the beginning */
                i = !known ? k : k == 0 ? place : k - 1;
                CopyMemory(out, view + sizeof(Header) + (SIZE_T)i * sizeof(Entry), sizeof(Entry));
                out->id[ID_CHARS - 1] = 0;
                out->name[NAME_CHARS - 1] = 0;
                out->hardware[NAME_CHARS - 1] = 0;
                out->unit[UNIT_CHARS - 1] = 0;
                if (Matches(m, out))
                {
                    found = NowUnixMs() - written < STALE_MS;
                    m->place = i;
                    break;
                }
            }
            MemoryBarrier();
            if (head->sequence == before)
            {
                break;
            }
            found = FALSE;
        }
        UnmapViewOfFile(view);
    }
    CloseHandle(h);
    return found;
}

EXPORT double Update(void* data)
{
    Measure* m = (Measure*)data;
    Entry e;
    if (!m)
    {
        return 0.0;
    }
    m->text[0] = 0;
    if (!m->sensor[0] || !Find(m, &e))
    {
        return 0.0;
    }
    switch (m->wanted)
    {
    case NAME: lstrcpynW(m->text, e.name, NAME_CHARS); return 0.0;
    case HARDWARE: lstrcpynW(m->text, e.hardware, NAME_CHARS); return 0.0;
    case UNIT: lstrcpynW(m->text, e.unit, NAME_CHARS); return 0.0;
    case ALARM: return (e.flags & 2u) ? 1.0 : 0.0;
    case MINIMUM: return e.min;
    case MAXIMUM: return e.max;
    default: return (e.flags & 1u) ? e.value : 0.0;
    }
}

/* NULL: Rainmeter shows the number, with the decimals of the meter. */
EXPORT LPCWSTR GetString(void* data)
{
    Measure* m = (Measure*)data;
    return m && m->wanted >= NAME ? m->text : NULL;
}

EXPORT void Finalize(void* data)
{
    if (data)
    {
        HeapFree(GetProcessHeap(), 0, data);
    }
}

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}
