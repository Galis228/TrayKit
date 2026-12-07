// TrayKitTap.dll — стилизация панели задач Windows 11 через XAML Diagnostics.
//
// Тот же механизм, что у Windhawk (Windows 11 Taskbar Styler) и TranslucentTB:
// TrayKit вызывает InitializeXamlDiagnosticsEx, и Проводник сам загружает эту библиотеку
// как «инструмент отладки XAML». Библиотека подписывается на изменения дерева элементов
// панели и меняет свойства прямоугольников фона (BackgroundFill / BackgroundStroke):
// отступы (плавающая панель), радиус углов, прозрачность и заливку.
//
// Настройки читаются из ini-файла, путь к которому TrayKit передаёт как initialization data.
// Перечитать настройки: TrayKit выставляет событие Local\TrayKitTapReload — библиотека
// переподписывается, получает дерево заново и применяет новые значения (или снимает свои).
//
// Сборка (mingw-w64):  x86_64-w64-mingw32-g++ -std=c++17 -O2 -shared -static -s
//                      -o TrayKitTap.dll TrayKitTap.cpp TrayKitTap.def -lole32 -loleaut32 -luuid -lgdi32 -luser32 -ldwmapi
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <ocidl.h>
#include <dwmapi.h>
#include "xamlom.h"
#include <map>
#include <string>
#include <vector>
#include <cstdio>
#include <cwchar>

// {1FF4D2D7-C3E2-433A-AE8F-A20BEA351CC8} — должен совпадать с TaskbarStyle.cs
static const CLSID CLSID_TrayKitTap = { 0x1ff4d2d7, 0xc3e2, 0x433a, { 0xae, 0x8f, 0xa2, 0x0b, 0xea, 0x35, 0x1c, 0xc8 } };

static const IID IID_IVTSCallback  = { 0xaa7a8931, 0x80e4, 0x4fec, { 0x8f, 0x3b, 0x55, 0x3f, 0x87, 0xb4, 0x96, 0x6e } };
static const IID IID_IVTSCallback2 = { 0xbad9eb88, 0xae77, 0x4397, { 0xb9, 0x48, 0x5f, 0xa2, 0xdb, 0x0a, 0x19, 0xea } };
static const IID IID_IVTS3         = { 0x0e79c6e0, 0x85a0, 0x4be8, { 0xb4, 0x1a, 0x65, 0x5c, 0xf1, 0xfd, 0x19, 0xbd } };
static const IID IID_IXamlDiag     = { 0x18c9e2b6, 0x3f43, 0x4116, { 0x9f, 0x2b, 0xff, 0x93, 0x5d, 0x77, 0x70, 0xd2 } };

static HMODULE g_module;
static CRITICAL_SECTION g_lock;
static std::wstring g_ini, g_log;
static IVisualTreeService3* g_vts;
static HANDLE g_reload;
static volatile LONG g_started;
static volatile LONG g_events;

// ------------------------------------------------------------------ журнал
static void Log(const wchar_t* fmt, ...)
{
    if (g_log.empty()) return;
    wchar_t buf[1024];
    va_list a; va_start(a, fmt); _vsnwprintf(buf, 1023, fmt, a); va_end(a); buf[1023] = 0;
    SYSTEMTIME t; GetLocalTime(&t);
    wchar_t line[1200];
    _snwprintf(line, 1199, L"%02d:%02d:%02d.%03d [%lu] %ls\r\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, GetCurrentThreadId(), buf);
    line[1199] = 0;
    char u8[3600];
    int n = WideCharToMultiByte(CP_UTF8, 0, line, -1, u8, sizeof(u8), nullptr, nullptr);
    if (n <= 1) return;
    HANDLE f = CreateFileW(g_log.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD w; WriteFile(f, u8, n - 1, &w, nullptr); CloseHandle(f);
}

// ------------------------------------------------------------------ настройки
struct Style
{
    bool enabled = false;
    std::wstring mode = L"acrylic";   // acrylic — системный материал, tint — своя полупрозрачная заливка, clear — без фона
    std::wstring color = L"#80202020";
    int opacity = 100;                // прозрачность материала в режиме acrylic, %
    int radius = 8, marginX = 6, marginY = 4;
    bool hideStroke = true;
    bool moveIcons = true;
    int blurType = 4;                 // 4 — акриловое размытие окна (оттенок рисует Windows), 3 — простое размытие            // отступ у всей панели (фон + кнопки + трей), как в Windhawk
};
static Style g_style;

static std::wstring IniStr(const wchar_t* key, const wchar_t* def)
{
    wchar_t b[256];
    GetPrivateProfileStringW(L"Style", key, def, b, 256, g_ini.c_str());
    return b;
}
static int IniInt(const wchar_t* key, int def, int lo, int hi)
{
    int v = (int)GetPrivateProfileIntW(L"Style", key, def, g_ini.c_str());
    return v < lo ? lo : v > hi ? hi : v;
}
static void ReadStyle()
{
    Style s;
    s.enabled = IniInt(L"Enabled", 0, 0, 1) != 0;
    s.mode = IniStr(L"Mode", L"acrylic");
    s.color = IniStr(L"Color", L"#80202020");
    s.opacity = IniInt(L"Opacity", 100, 0, 100);
    s.radius = IniInt(L"Radius", 8, 0, 40);
    s.marginX = IniInt(L"MarginX", 6, 0, 400);
    s.marginY = IniInt(L"MarginY", 4, 0, 30);
    s.hideStroke = IniInt(L"HideStroke", 1, 0, 1) != 0;
    s.moveIcons = IniInt(L"MoveIcons", 1, 0, 1) != 0;
    s.blurType = IniInt(L"BlurType", 4, 3, 5);
    EnterCriticalSection(&g_lock); g_style = s; LeaveCriticalSection(&g_lock);
    Log(L"Настройки: enabled=%d mode=%ls color=%ls opacity=%d radius=%d margin=%d,%d hideStroke=%d moveIcons=%d",
        s.enabled, s.mode.c_str(), s.color.c_str(), s.opacity, s.radius, s.marginX, s.marginY, s.hideStroke, s.moveIcons);
}

// ------------------------------------------------------------------ дерево элементов
struct Node { InstanceHandle parent; std::wstring type, name; };
static std::map<InstanceHandle, Node> g_tree;
static std::map<InstanceHandle, std::vector<unsigned>> g_applied;   // что мы поменяли — чтобы вернуть как было
static std::map<std::wstring, std::wstring> g_typeOk;               // какое имя типа сработало в CreateInstance

static bool EndsWith(const std::wstring& s, const wchar_t* t)
{
    size_t n = wcslen(t);
    return s.size() >= n && s.compare(s.size() - n, n, t) == 0;
}

// Прямоугольник фона панели: имя BackgroundFill/BackgroundStroke, а выше по дереву — Taskbar.TaskbarBackground.
static int Kind(const Node& n, InstanceHandle parent)
{
    if (!EndsWith(n.type, L"Rectangle")) return 0;
    int k = n.name == L"BackgroundFill" ? 1 : n.name == L"BackgroundStroke" ? 2 : 0;
    if (!k) return 0;
    InstanceHandle p = parent;
    bool known = false;
    for (int i = 0; i < 5 && p; i++)
    {
        auto it = g_tree.find(p);
        if (it == g_tree.end()) break;
        known = true;
        if (it->second.type.find(L"TaskbarBackground") != std::wstring::npos) return k;
        p = it->second.parent;
    }
    return known ? 0 : k;   // предков не знаем — доверяем имени
}

static std::map<std::wstring, unsigned> g_propCache;   // номера свойств одинаковы для всех элементов

static void FreeChain(unsigned sc, PropertyChainSource* src, unsigned pc, PropertyChainValue* val)
{
    for (unsigned i = 0; i < sc; i++)
    {
        SysFreeString(src[i].TargetType); SysFreeString(src[i].Name);
        SysFreeString(src[i].SrcInfo.FileName); SysFreeString(src[i].SrcInfo.Hash);
    }
    for (unsigned i = 0; i < pc; i++)
    {
        SysFreeString(val[i].Type); SysFreeString(val[i].DeclaringType); SysFreeString(val[i].ValueType);
        SysFreeString(val[i].ItemType); SysFreeString(val[i].Value); SysFreeString(val[i].PropertyName);
    }
    if (src) CoTaskMemFree(src);
    if (val) CoTaskMemFree(val);
}

// GetPropertyIndex на многих сборках Windows отвечает E_INVALIDARG, пока у элемента не запрошена
// цепочка значений свойств. Поэтому номер берём из самой цепочки (так же делает Windhawk).
static bool g_chainLogged;
static unsigned PropIndex(InstanceHandle h, const wchar_t* name)
{
    auto c = g_propCache.find(name);
    if (c != g_propCache.end()) return c->second;

    unsigned sc = 0, pc = 0, found = (unsigned)-1;
    PropertyChainSource* src = nullptr;
    PropertyChainValue* val = nullptr;
    HRESULT hr = g_vts->GetPropertyValuesChain(h, &sc, &src, &pc, &val);
    if (SUCCEEDED(hr))
    {
        for (unsigned i = 0; i < pc; i++)
            if (val[i].PropertyName && wcscmp(val[i].PropertyName, name) == 0) { found = val[i].Index; break; }
        if (found == (unsigned)-1 && !g_chainLogged)
        {
            g_chainLogged = true;
            std::wstring names;
            for (unsigned i = 0; i < pc && i < 80; i++) { if (val[i].PropertyName) names += val[i].PropertyName; names += L" "; }
            Log(L"Свойства элемента (%u): %ls", pc, names.c_str());
        }
        FreeChain(sc, src, pc, val);
    }
    else Log(L"GetPropertyValuesChain = 0x%08X", (unsigned)hr);

    if (found == (unsigned)-1)
    {
        unsigned idx = 0;
        hr = g_vts->GetPropertyIndex(h, name, &idx);
        if (SUCCEEDED(hr)) found = idx;
        else { Log(L"Свойство %ls не найдено (0x%08X)", name, (unsigned)hr); return (unsigned)-1; }
    }
    Log(L"Свойство %ls = #%u", name, found);
    g_propCache[name] = found;
    return found;
}

// Создаёт значение по строке. Имена типов для простых значений в разных сборках Windows разные,
// поэтому пробуем несколько вариантов и запоминаем сработавший.
static InstanceHandle Make(const wchar_t* const* types, const std::wstring& value)
{
    std::wstring key = types[0];
    auto ok = g_typeOk.find(key);
    for (int i = 0; types[i]; i++)
    {
        const wchar_t* t = ok != g_typeOk.end() ? ok->second.c_str() : types[i];
        BSTR bt = SysAllocString(t), bv = SysAllocString(value.c_str());
        InstanceHandle h = 0;
        HRESULT hr = g_vts->CreateInstance(bt, bv, &h);
        SysFreeString(bt); SysFreeString(bv);
        if (SUCCEEDED(hr) && h) { if (ok == g_typeOk.end()) { g_typeOk[key] = t; Log(L"Тип значения: %ls", t); } return h; }
        Log(L"CreateInstance(%ls, %ls) = 0x%08X", t, value.c_str(), (unsigned)hr);
        if (ok != g_typeOk.end()) { g_typeOk.erase(ok); ok = g_typeOk.end(); }
    }
    return 0;
}

static const wchar_t* T_DOUBLE[] = { L"Windows.Foundation.Double", L"Double", L"System.Double", L"x:Double", nullptr };
static const wchar_t* T_THICK[] = { L"Windows.UI.Xaml.Thickness", nullptr };
static const wchar_t* T_VIS[] = { L"Windows.UI.Xaml.Visibility", nullptr };
static const wchar_t* T_BRUSH[] = { L"Windows.UI.Xaml.Media.SolidColorBrush", L"Windows.UI.Xaml.Media.Brush", nullptr };

static void Set(InstanceHandle h, const wchar_t* prop, const wchar_t* const* types, const std::wstring& value)
{
    unsigned idx = PropIndex(h, prop);
    if (idx == (unsigned)-1) return;
    InstanceHandle v = Make(types, value);
    if (!v) return;
    HRESULT hr = g_vts->SetProperty(h, v, idx);
    if (FAILED(hr)) { Log(L"SetProperty(%ls = %ls) = 0x%08X", prop, value.c_str(), (unsigned)hr); return; }
    g_applied[h].push_back(idx);
}

static std::wstring Num(double d) { wchar_t b[32]; _snwprintf(b, 31, L"%g", d); b[31] = 0; return b; }

static void Restore(InstanceHandle h)
{
    auto it = g_applied.find(h);
    if (it == g_applied.end()) return;
    for (unsigned idx : it->second) g_vts->ClearProperty(h, idx);
    g_applied.erase(it);
}

static std::wstring Thick(int l, int t, int r, int b) { return Num(l) + L"," + Num(t) + L"," + Num(r) + L"," + Num(b); }

// kind: 1 — BackgroundFill, 2 — BackgroundStroke, 3 — сетка панели (родитель TaskbarBackground), 4 — трей.
static void Apply(InstanceHandle h, int kind, const Style& s)
{
    Restore(h);
    if (!s.enabled) return;
    if (kind == 3) { if (s.moveIcons && s.marginX) Set(h, L"Margin", T_THICK, Thick(s.marginX, 0, s.marginX, 0)); return; }
    if (kind == 4) { if (s.moveIcons && s.marginX) Set(h, L"Margin", T_THICK, Thick(0, 0, s.marginX, 0)); return; }
    // При сдвиге всей панели фон по бокам уже отодвинут вместе с сеткой — у прямоугольника остаются только вертикальные отступы.
    int mx = s.moveIcons ? 0 : s.marginX;
    std::wstring margin = Thick(mx, s.marginY, mx, s.marginY);
    if (kind == 2 && (s.hideStroke || s.mode == L"clear")) { Set(h, L"Visibility", T_VIS, L"Collapsed"); return; }
    Set(h, L"Margin", T_THICK, margin);
    Set(h, L"RadiusX", T_DOUBLE, Num(s.radius));
    Set(h, L"RadiusY", T_DOUBLE, Num(s.radius));
    if (kind != 1) return;
    if (s.mode == L"clear") Set(h, L"Fill", T_BRUSH, L"#00000000");
    else if (s.mode == L"tint") Set(h, L"Fill", T_BRUSH, s.color);
    // Размытие делает само окно (ApplyWindows). При акриле оттенок рисует Windows — XAML-фон прозрачный;
    // при простом размытии оттенок рисуем заливкой сверху.
    else Set(h, L"Fill", T_BRUSH, s.blurType == 4 ? std::wstring(L"#00000000") : s.color);   // 5 — системный фон окна, оттенок рисуем сами
}

// Трей (часы, значки) — отдельный элемент справа. Если он лежит внутри сетки панели, сдвигать его не нужно:
// он уже смещён вместе с ней.
static bool TrayOutsideFrame(InstanceHandle parent)
{
    InstanceHandle p = parent;
    for (int i = 0; i < 30 && p; i++)
    {
        auto it = g_tree.find(p);
        if (it == g_tree.end()) return true;
        if (it->second.type.find(L"TaskbarFrame") != std::wstring::npos) return false;
        p = it->second.parent;
    }
    return true;
}

// ------------------------------------------------------------------ подписка на дерево
class Watcher : public IVisualTreeServiceCallback2
{
    LONG refs = 1;
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_IVTSCallback || riid == IID_IVTSCallback2) { *ppv = this; AddRef(); return S_OK; }
        *ppv = nullptr; return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { return InterlockedDecrement(&refs); }   // живёт до выгрузки Проводника

    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation rel, VisualElement el, VisualMutationType m) override
    {
        try { Handle(rel, el, m); } catch (...) { Log(L"Исключение в обработчике"); }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) override { return S_OK; }

    static void Handle(const ParentChildRelation& rel, const VisualElement& el, VisualMutationType m)
    {
        InterlockedIncrement(&g_events);
        EnterCriticalSection(&g_lock);
        if (m == Remove)
        {
            g_tree.erase(el.Handle);
            g_applied.erase(el.Handle);
        }
        else
        {
            Node n;
            n.parent = rel.Parent;
            n.type = el.Type ? el.Type : L"";
            n.name = el.Name ? el.Name : L"";
            g_tree[el.Handle] = n;
            Style st = g_style;
            if (EndsWith(n.type, L"TaskbarBackground") && rel.Parent)
            {
                Log(L"Найдена сетка панели, отступ %d px", st.marginX);
                Apply(rel.Parent, 3, st);
            }
            else if (EndsWith(n.type, L"SystemTrayFrame") && TrayOutsideFrame(rel.Parent))
            {
                Log(L"Найден трей (%ls), отступ справа %d px", n.type.c_str(), st.marginX);
                Apply(el.Handle, 4, st);
            }
            int k = Kind(n, rel.Parent);
            if (k)
            {
                Log(L"Найден %ls (%ls), применяю стиль", n.name.c_str(), n.type.c_str());
                Style s = g_style;
                Apply(el.Handle, k, s);
            }
        }
        LeaveCriticalSection(&g_lock);
    }
};
static Watcher g_watcher;

// ------------------------------------------------------------------ размытие окна панели
// Фон панели в XAML — обычная заливка, размыть то, что под панелью, она не может. Поэтому, как TranslucentTB
// и RoundedTB, включаем размытие самому окну (SetWindowCompositionAttribute), а форму окна обрезаем
// по скруглённому прямоугольнику фона — за его краями виден рабочий стол без размытия.
struct AccentPolicy { int state, flags; DWORD color; int anim; };
struct WinCompAttr { int attr; void* data; SIZE_T size; };
typedef BOOL(WINAPI* SWCA)(HWND, WinCompAttr*);

// "#AARRGGBB" → 0xAABBGGRR (формат цвета акцента). У акрила альфа не может быть нулевой.
static DWORD AccentColor(const Style& s)
{
    unsigned v = 0x80202020;
    if (s.color.size() == 9 && s.color[0] == L'#') v = (unsigned)wcstoul(s.color.c_str() + 1, nullptr, 16);
    unsigned a = v >> 24, r = (v >> 16) & 0xFF, g = (v >> 8) & 0xFF, b = v & 0xFF;
    if (s.blurType == 4 && a < 1) a = 1;
    if (s.blurType == 3) a = 0;   // при простом размытии оттенок рисует XAML
    return (a << 24) | (b << 16) | (g << 8) | r;
}

struct WinState { RECT rc; bool styled; };
static std::map<HWND, WinState> g_wins;

static BOOL CALLBACK CollectTaskbars(HWND h, LPARAM lp)
{
    wchar_t cls[64];
    DWORD pid = 0;
    GetWindowThreadProcessId(h, &pid);
    if (pid == GetCurrentProcessId() && GetClassNameW(h, cls, 64) &&
        (wcscmp(cls, L"Shell_TrayWnd") == 0 || wcscmp(cls, L"Shell_SecondaryTrayWnd") == 0))
        ((std::vector<HWND>*)lp)->push_back(h);
    return TRUE;
}

static void StyleWindow(HWND h, const Style& s, bool on)
{
    static SWCA swca = (SWCA)GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetWindowCompositionAttribute");
    // Тип 5 — системный фон окна Windows 11 (DWMWA_SYSTEMBACKDROP_TYPE = акрил): он часть окна
    // и, в отличие от акцента, может учитывать его форму. Акцент при этом выключаем.
    bool sys = on && s.blurType == 5;
    static std::map<HWND, bool> sysSet;   // трогаем системный фон, только если сами его включали
    if (sys || sysSet[h])
    {
        sysSet[h] = sys;
        int bd = sys ? 3 /*DWMSBT_TRANSIENTWINDOW*/ : 0;
        HRESULT h1 = DwmSetWindowAttribute(h, 38 /*DWMWA_SYSTEMBACKDROP_TYPE*/, &bd, sizeof(bd));
        MARGINS m = { sys ? -1 : 0, sys ? -1 : 0, sys ? -1 : 0, sys ? -1 : 0 };
        HRESULT h2 = DwmExtendFrameIntoClientArea(h, &m);
        if (sys) Log(L"Системный фон окна: 0x%08X, рамка: 0x%08X", (unsigned)h1, (unsigned)h2);
    }
    AccentPolicy ap = { on && !sys ? s.blurType : 0, on && !sys ? 2 : 0, on && !sys ? AccentColor(s) : 0, 0 };
    WinCompAttr d = { 19 /*WCA_ACCENT_POLICY*/, &ap, sizeof(ap) };
    BOOL ok = swca ? swca(h, &d) : FALSE;
    if (!on)
    {
        SetWindowRgn(h, nullptr, TRUE);
        DWM_BLURBEHIND off = { DWM_BB_ENABLE, FALSE, nullptr, FALSE };
        DwmEnableBlurBehindWindow(h, &off);
        return;
    }
    RECT rc; GetWindowRect(h, &rc);
    UINT dpi = 96;
    typedef UINT(WINAPI* GDFW)(HWND);
    static GDFW gdfw = (GDFW)GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetDpiForWindow");
    if (gdfw) dpi = gdfw(h);
    double k = dpi / 96.0;
    int w = rc.right - rc.left, hgt = rc.bottom - rc.top;
    int mx = (int)(s.marginX * k + 0.5), my = (int)(s.marginY * k + 0.5), r = (int)(s.radius * 2 * k + 0.5);
    if (2 * mx >= w - 20) mx = 0;
    if (2 * my >= hgt - 10) my = 0;
    HRGN rgn = r > 0 ? CreateRoundRectRgn(mx, my, w - mx + 1, hgt - my + 1, r, r) : CreateRectRgn(mx, my, w - mx, hgt - my);
    // Размытие акцента Windows 11 игнорирует форму окна, но учитывает область blur-behind DWM:
    // задаём её тем же скруглённым прямоугольником.
    HRGN blurRgn = r > 0 ? CreateRoundRectRgn(mx, my, w - mx + 1, hgt - my + 1, r, r) : CreateRectRgn(mx, my, w - mx, hgt - my);
    DWM_BLURBEHIND bb = { DWM_BB_ENABLE | DWM_BB_BLURREGION, TRUE, blurRgn, FALSE };
    HRESULT bhr = DwmEnableBlurBehindWindow(h, &bb);
    DeleteObject(blurRgn);
    Log(L"Область размытия DWM: 0x%08X", (unsigned)bhr);
    BOOL rok = SetWindowRgn(h, rgn, TRUE);
    if (!rok) { Log(L"SetWindowRgn не удалось: %lu", GetLastError()); DeleteObject(rgn); }
    Log(L"Размытие окна панели %p (тип %d, цвет %08X): %ls, форма %dx%d, отступы %d/%d px", h, s.blurType, (unsigned)AccentColor(s), ok ? L"включено" : L"не удалось", w, hgt, mx, my);
}

// Проводник может сам переустановить эффект окна панели — проверяем и возвращаем размытие.
static int g_resetLogged;
static void KeepBlur(HWND h, const Style& s)
{
    static SWCA gwca = (SWCA)GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetWindowCompositionAttribute");
    static SWCA swca = (SWCA)GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetWindowCompositionAttribute");
    if (!gwca || !swca) return;
    AccentPolicy ap = {};
    WinCompAttr d = { 19, &ap, sizeof(ap) };
    if (!gwca(h, &d)) return;
    if (s.blurType == 5 || ap.state == s.blurType) return;
    if (g_resetLogged++ < 5) Log(L"Эффект окна панели сброшен (state=%d) — возвращаю размытие", ap.state);
    AccentPolicy np = { s.blurType, 2, AccentColor(s), 0 };
    WinCompAttr nd = { 19, &np, sizeof(np) };
    swca(h, &nd);
}

// Вызывается из рабочего потока (не из обработчика дерева): SetWindowRgn ждёт поток окна панели.
static void ApplyWindows(bool force)
{
    EnterCriticalSection(&g_lock); Style s = g_style; LeaveCriticalSection(&g_lock);
    bool on = s.enabled && s.mode == L"acrylic";
    std::vector<HWND> list;
    EnumWindows(CollectTaskbars, (LPARAM)&list);
    for (HWND h : list)
    {
        RECT rc; GetWindowRect(h, &rc);
        WinState& st = g_wins[h];
        bool moved = memcmp(&rc, &st.rc, sizeof(rc)) != 0;
        if (on && (force || moved || !st.styled)) { StyleWindow(h, s, true); st.styled = true; }
        else if (on)
        {
            KeepBlur(h, s);
            // Проводник может снять форму окна — проверяем и возвращаем.
            HRGN tmp = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(h, tmp);
            DeleteObject(tmp);
            if (type == ERROR || type == NULLREGION)
            {
                static int lost;
                if (lost++ < 5) Log(L"Форма окна панели снята (тип %d) — возвращаю", type);
                StyleWindow(h, s, true);
            }
        }
        else if (!on && st.styled) { StyleWindow(h, s, false); st.styled = false; }
        st.rc = rc;
    }
}

static DWORD WINAPI WatchThread(LPVOID)
{
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ReadStyle();
    HRESULT hr = g_vts->AdviseVisualTreeChange(&g_watcher);
    Log(L"AdviseVisualTreeChange = 0x%08X", (unsigned)hr);
    ApplyWindows(true);
    int ticks = 0;
    for (;;)
    {
        // Раз в 2 с проверяем, не изменился ли размер окон панели (тогда обновляем форму);
        // раз в минуту пишем, сколько изменений дерева пришло, — чтобы видеть, не грузим ли мы Проводник.
        if (WaitForSingleObject(g_reload, 2000) == WAIT_TIMEOUT)
        {
            ApplyWindows(false);
            if (++ticks % 30 == 0)
            {
                LONG n = InterlockedExchange(&g_events, 0);
                if (n) Log(L"Изменений дерева за минуту: %ld", n);
            }
            continue;
        }
        Log(L"Перечитываю настройки");
        ReadStyle();
        // Повторная подписка заново присылает всё дерево — так стиль применяется (или снимается) на UI-потоке.
        hr = g_vts->UnadviseVisualTreeChange(&g_watcher);
        EnterCriticalSection(&g_lock); g_tree.clear(); LeaveCriticalSection(&g_lock);
        hr = g_vts->AdviseVisualTreeChange(&g_watcher);
        Log(L"Переподписка = 0x%08X", (unsigned)hr);
        ApplyWindows(true);
    }
}

// ------------------------------------------------------------------ COM-объект, который создаёт Проводник
class Tap : public IObjectWithSite
{
    LONG refs = 1;
    IUnknown* site = nullptr;
public:
    virtual ~Tap() { if (site) site->Release(); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_IObjectWithSite) { *ppv = this; AddRef(); return S_OK; }
        *ppv = nullptr; return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { LONG r = InterlockedDecrement(&refs); if (!r) delete this; return r; }

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* s) override
    {
        if (site) site->Release();
        site = s;
        if (!s) return S_OK;
        s->AddRef();

        IXamlDiagnostics* diag = nullptr;
        if (SUCCEEDED(s->QueryInterface(IID_IXamlDiag, (void**)&diag)) && diag)
        {
            BSTR init = nullptr;
            if (SUCCEEDED(diag->GetInitializationData(&init)) && init)
            {
                g_ini = init;
                SysFreeString(init);
                size_t slash = g_ini.find_last_of(L"\\/");
                g_log = (slash == std::wstring::npos ? L"" : g_ini.substr(0, slash + 1)) + L"tap.log";
                WIN32_FILE_ATTRIBUTE_DATA fa;
                if (GetFileAttributesExW(g_log.c_str(), GetFileExInfoStandard, &fa) && fa.nFileSizeLow > 256 * 1024) DeleteFileW(g_log.c_str());
            }
            diag->Release();
        }
        Log(L"Библиотека загружена в Проводник (pid %lu)", GetCurrentProcessId());

        if (InterlockedExchange(&g_started, 1))
        {
            // Повторное подключение к уже настроенному Проводнику: просто перечитать настройки.
            Log(L"Уже работаю — перечитываю настройки");
            SetEvent(g_reload);
            return S_OK;
        }
        HRESULT hr = s->QueryInterface(IID_IVTS3, (void**)&g_vts);
        if (FAILED(hr) || !g_vts) { Log(L"Нет IVisualTreeService3: 0x%08X", (unsigned)hr); g_started = 0; return hr; }
        g_reload = CreateEventW(nullptr, FALSE, FALSE, L"Local\\TrayKitTapReload");
        // Метка версии: имя файла библиотеки содержит её хеш. По ней TrayKit понимает,
        // что в Проводнике осталась старая библиотека и его нужно перезапустить.
        wchar_t path[MAX_PATH] = L"";
        GetModuleFileNameW(g_module, path, MAX_PATH);
        std::wstring name = path;
        size_t sl = name.find_last_of(L"\\/");
        if (sl != std::wstring::npos) name = name.substr(sl + 1);
        size_t dot = name.find_last_of(L'.');
        if (dot != std::wstring::npos) name = name.substr(0, dot);
        CreateEventW(nullptr, TRUE, FALSE, (L"Local\\" + name).c_str());
        Log(L"Версия: %ls", name.c_str());
        // Подписываться прямо здесь нельзя — Проводник ждёт возврата из SetSite, получится взаимоблокировка.
        HANDLE t = CreateThread(nullptr, 0, WatchThread, nullptr, 0, nullptr);
        if (t) CloseHandle(t);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID riid, void** ppv) override
    {
        if (!site) { *ppv = nullptr; return E_FAIL; }
        return site->QueryInterface(riid, ppv);
    }
};

class Factory : public IClassFactory
{
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_IClassFactory) { *ppv = this; return S_OK; }
        *ppv = nullptr; return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return 2; }
    ULONG STDMETHODCALLTYPE Release() override { return 1; }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (outer) return CLASS_E_NOAGGREGATION;
        Tap* t = new Tap();
        HRESULT hr = t->QueryInterface(riid, ppv);
        t->Release();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override { return S_OK; }
};
static Factory g_factory;

extern "C" HRESULT WINAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    if (clsid != CLSID_TrayKitTap) return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.QueryInterface(riid, ppv);
}

// Выгружать нельзя: колбэки и поток живут, пока жив Проводник.
extern "C" HRESULT WINAPI DllCanUnloadNow() { return S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = h;
        InitializeCriticalSection(&g_lock);
        DisableThreadLibraryCalls(h);
        // Держим ссылку на себя, чтобы библиотеку не выгрузили вместе с объектом.
        HMODULE self;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, (LPCWSTR)&DllCanUnloadNow, &self);
    }
    return TRUE;
}
