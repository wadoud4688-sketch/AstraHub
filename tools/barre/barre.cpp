// Barre des tâches de Windows 11 : module chargé dans l'Explorateur par AstraHub.
//
// Windows 11 dessine le fond de la barre en XAML, à l'intérieur de l'Explorateur : aucun réglage ni appel extérieur ne le
// rend transparent. Ce module passe par l'interface de diagnostic XAML de Windows (xamlOM.h), repère les deux rectangles du
// fond (BackgroundFill et BackgroundStroke de Taskbar.TaskbarBackground) et change leur pinceau. Rien d'autre n'est touché :
// ni les icônes, ni les fichiers de Windows, ni le registre. Le mode 0 rend les pinceaux d'origine.
//
// AstraHub commande le module par WM_COPYDATA, adressé à une fenêtre invisible de l'Explorateur.
#include <windows.h>
#include <ocidl.h>
#include <xamlOM.h>
#undef GetCurrentTime
#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Core.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Shapes.h>
#include <list>
#include <mutex>
#include <string>
#include <string_view>

namespace wf = winrt::Windows::Foundation;
namespace wux = winrt::Windows::UI::Xaml;
using wux::Media::Brush;
using Fond = wux::Shapes::Rectangle;

// {6C0C9B1E-5B0B-4C57-9B7E-2D4A61F0A3C8}
static constexpr CLSID ModuleId = { 0x6c0c9b1e, 0x5b0b, 0x4c57, { 0x9b, 0x7e, 0x2d, 0x4a, 0x61, 0xf0, 0xa3, 0xc8 } };
static constexpr wchar_t WindowClass[] = L"AstraHub.Barre";
static constexpr wchar_t Version[] = L"1";
static constexpr ULONG_PTR Order = 0x41535431;      // « AST1 »
static constexpr UINT AskState = WM_APP + 1;        // réponse : nombre de fonds trouvés

enum class Look : UINT32 { Normal = 0, Clear = 1, Blur = 2 };

#pragma pack(push, 4)
struct Command { UINT32 look; UINT32 argb; };       // couleur et opacité de la teinte
#pragma pack(pop)

static HINSTANCE g_module;
static std::wstring g_owner = L"Taskbar.TaskbarBackground";
static std::mutex g_lock;
static Command g_command{};
static HWND g_window;

// ───────────── Un rectangle du fond ─────────────
struct Part
{
    InstanceHandle handle{};
    winrt::weak_ref<Fond> shape;
    bool stroke{};
    bool ours{};                      // notre pinceau est en place
    bool busy{};                      // changement fait par nous : ne pas le prendre pour celui de Windows
    wf::IInspectable original{ nullptr };
    Brush mine{ nullptr };
    int64_t token{};
};
static std::list<std::shared_ptr<Part>> g_parts;

static Brush Make(const Command& c, bool stroke)
{
    winrt::Windows::UI::Color color{ BYTE(c.argb >> 24), BYTE(c.argb >> 16), BYTE(c.argb >> 8), BYTE(c.argb) };
    // Le fin trait du haut disparaît avec le fond, sinon une ligne reste seule à l'écran.
    if (stroke) return wux::Media::SolidColorBrush(winrt::Windows::UI::Color{ 0, 0, 0, 0 });
    if (Look(c.look) == Look::Clear) return wux::Media::SolidColorBrush(color);
    wux::Media::AcrylicBrush glass;
    glass.BackgroundSource(wux::Media::AcrylicBackgroundSource::HostBackdrop);
    glass.TintColor(winrt::Windows::UI::Color{ 255, color.R, color.G, color.B });
    glass.TintOpacity(color.A / 255.0);
    glass.TintLuminosityOpacity(wf::IReference<double>(color.A / 255.0));
    glass.FallbackColor(color);
    return glass;
}

static void Restore(Part& p, const Fond& shape)
{
    if (!p.ours) return;
    p.busy = true;
    if (p.original && p.original != wux::DependencyProperty::UnsetValue()) shape.SetValue(wux::Shapes::Shape::FillProperty(), p.original);
    else shape.ClearValue(wux::Shapes::Shape::FillProperty());
    p.busy = false;
    p.ours = false;
    p.original = nullptr;
    p.mine = nullptr;
}

// Toujours sur le fil du rectangle.
static void Paint(Part& p, const Command& c)
{
    auto shape = p.shape.get();
    if (!shape) return;
    if (Look(c.look) != Look::Clear && Look(c.look) != Look::Blur) { Restore(p, shape); return; }
    if (!p.ours) p.original = shape.ReadLocalValue(wux::Shapes::Shape::FillProperty());
    p.ours = true;
    p.mine = Make(c, p.stroke);
    p.busy = true;
    shape.Fill(p.mine);
    p.busy = false;
}

static void PaintSafely(const std::shared_ptr<Part>& p, const Command& c) noexcept
{
    try
    {
        auto shape = p->shape.get();
        if (!shape) return;
        auto queue = shape.Dispatcher();
        if (!queue || queue.HasThreadAccess()) { Paint(*p, c); return; }
        queue.RunAsync(winrt::Windows::UI::Core::CoreDispatcherPriority::Normal, [p, c] { try { Paint(*p, c); } catch (...) { } });
    }
    catch (...) { }
}

static void PaintAll()
{
    std::list<std::shared_ptr<Part>> parts;
    Command c;
    { std::lock_guard hold(g_lock); parts = g_parts; c = g_command; }
    for (auto& p : parts) PaintSafely(p, c);
}

// ───────────── Fenêtre qui reçoit les ordres d'AstraHub ─────────────
static LRESULT CALLBACK OnMessage(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == WM_COPYDATA)
    {
        auto data = reinterpret_cast<const COPYDATASTRUCT*>(l);
        if (!data || data->dwData != Order || data->cbData != sizeof(Command) || !data->lpData) return 0;
        Command c;
        memcpy(&c, data->lpData, sizeof c);
        if (c.look > UINT32(Look::Blur)) return 0;
        { std::lock_guard hold(g_lock); g_command = c; }
        PaintAll();
        return 1;
    }
    if (m == AskState)
    {
        std::lock_guard hold(g_lock);
        LRESULT n = 0;
        for (auto& p : g_parts) if (!p->stroke && p->shape.get()) n++;
        return n;
    }
    return DefWindowProcW(h, m, w, l);
}

static void OpenWindow()
{
    if (g_window) return;
    WNDCLASSW c{};
    c.lpfnWndProc = OnMessage;
    c.hInstance = g_module;
    c.lpszClassName = WindowClass;
    RegisterClassW(&c);
    g_window = CreateWindowExW(0, WindowClass, Version, 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, g_module, nullptr);
}

// ───────────── Repérage du fond de la barre ─────────────
static bool InTaskbar(wux::DependencyObject item)
{
    for (int i = 0; i < 6 && item; i++)
    {
        item = wux::Media::VisualTreeHelper::GetParent(item);
        if (item && std::wstring_view(winrt::get_class_name(item)) == g_owner) return true;
    }
    return false;
}

struct Watcher : winrt::implements<Watcher, IVisualTreeServiceCallback2, winrt::non_agile>
{
    winrt::com_ptr<IXamlDiagnostics> diagnostics;
    winrt::com_ptr<IVisualTreeService3> tree;

    explicit Watcher(IUnknown* site)
    {
        winrt::check_hresult(site->QueryInterface(diagnostics.put()));
        tree = diagnostics.as<IVisualTreeService3>();
        BSTR text{};
        if (SUCCEEDED(diagnostics->GetInitializationData(&text)) && text) { if (*text) g_owner = text; SysFreeString(text); }
    }

    void Start()
    {
        // L'abonnement attend le fil d'interface : demandé depuis ce même fil, il se bloquerait.
        AddRef();
        HANDLE thread = CreateThread(nullptr, 0, [](void* self) -> DWORD
        {
            winrt::com_ptr<Watcher> me;
            me.attach(static_cast<Watcher*>(self));
            me->tree->AdviseVisualTreeChange(me.get());
            return 0;
        }, this, 0, nullptr);
        if (thread) CloseHandle(thread); else Release();
    }

    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation, VisualElement e, VisualMutationType change) noexcept override
    {
        try
        {
            if (change == Remove)
            {
                std::lock_guard hold(g_lock);
                g_parts.remove_if([&](auto& p) { return p->handle == e.Handle; });
                return S_OK;
            }
            if (!e.Name || !e.Type) return S_OK;
            bool stroke = wcscmp(e.Name, L"BackgroundStroke") == 0;
            if (!stroke && wcscmp(e.Name, L"BackgroundFill") != 0) return S_OK;
            wf::IInspectable item;
            if (FAILED(diagnostics->GetIInspectableFromHandle(e.Handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(item))))) return S_OK;
            auto shape = item.try_as<Fond>();
            if (!shape) return S_OK;
            // Pas encore rattaché à la barre au moment de l'annonce : on regarde aussi quand il s'affiche.
            if (InTaskbar(shape)) Keep(e.Handle, shape, stroke);
            else
            {
                auto token = std::make_shared<winrt::event_token>();
                auto handle = e.Handle;
                *token = shape.Loaded([token, handle, stroke](wf::IInspectable const& sender, auto&&)
                {
                    try
                    {
                        auto s = sender.as<Fond>();
                        s.Loaded(*token);
                        if (InTaskbar(s)) Keep(handle, s, stroke);
                    }
                    catch (...) { }
                });
            }
        }
        catch (...) { }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override { return S_OK; }

    static void Keep(InstanceHandle handle, const Fond& shape, bool stroke)
    {
        auto p = std::make_shared<Part>();
        p->handle = handle;
        p->shape = shape;
        p->stroke = stroke;
        Command c;
        {
            std::lock_guard hold(g_lock);
            for (auto& known : g_parts) if (known->handle == handle) return;
            g_parts.push_back(p);
            c = g_command;
        }
        // Windows repeint son fond (thème clair ou sombre…) : sa valeur est retenue pour l'annulation, la nôtre revient.
        std::weak_ptr<Part> weak = p;
        p->token = shape.RegisterPropertyChangedCallback(wux::Shapes::Shape::FillProperty(), [weak](wux::DependencyObject const& sender, wux::DependencyProperty const&)
        {
            auto part = weak.lock();
            if (!part || part->busy || !part->ours) return;
            try
            {
                part->original = sender.ReadLocalValue(wux::Shapes::Shape::FillProperty());
                part->busy = true;
                sender.as<Fond>().Fill(part->mine);
            }
            catch (...) { }
            part->busy = false;
        });
        OpenWindow();
        PaintSafely(p, c);
    }
};

// ───────────── Entrée demandée par le diagnostic XAML ─────────────
struct Site : winrt::implements<Site, IObjectWithSite, winrt::non_agile>
{
    winrt::com_ptr<IUnknown> site;
    static inline winrt::com_ptr<Watcher> watcher;

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) noexcept override
    {
        try
        {
            site.copy_from(value);
            if (!value || watcher) return S_OK;
            // Le module reste chargé tant que l'Explorateur tourne : ses fonctions sont branchées sur la barre.
            HMODULE keep;
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, reinterpret_cast<LPCWSTR>(&ModuleId), &keep);
            watcher = winrt::make_self<Watcher>(value);
            watcher->Start();
            return S_OK;
        }
        catch (...) { return winrt::to_hresult(); }
    }

    HRESULT STDMETHODCALLTYPE GetSite(REFIID id, void** result) noexcept override
    {
        if (!site) { *result = nullptr; return E_FAIL; }
        return site->QueryInterface(id, result);
    }
};

struct Factory : winrt::implements<Factory, IClassFactory>
{
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID id, void** result) noexcept override
    {
        *result = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        try { return winrt::make<Site>().as(id, result); } catch (...) { return winrt::to_hresult(); }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID id, void** result)
{
    *result = nullptr;
    if (clsid != ModuleId) return CLASS_E_CLASSNOTAVAILABLE;
    try { return winrt::make<Factory>().as(id, result); } catch (...) { return winrt::to_hresult(); }
}

STDAPI DllCanUnloadNow() { return S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, void*)
{
    if (reason == DLL_PROCESS_ATTACH) { g_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
