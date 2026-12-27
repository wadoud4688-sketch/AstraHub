// Contrôle du moteur de son, sans toucher au son du PC : le module est chargé ici comme le ferait Windows, on lui passe des
// sons fabriqués et on mesure ce qui sort. Usage : essai.exe <AstraSon.dll>
#include <initguid.h>
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioenginebaseapo.h>
#include <audiomediatype.h>
#include <complex>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <random>
#include <string>
#include <thread>
#include <vector>
#include "moteur.h"

using namespace astra;
DEFINE_GUID(CLSID_AstraSon, 0xb3a7f0c2, 0x6e1d, 0x4c58, 0x9a, 0x44, 0x7d, 0x2e, 0x90, 0xc1, 0xa5, 0xf6);
DEFINE_GUID(Flottant, 0x00000003, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71);

static int g_fautes, g_controles;
static void Verifier(bool bien, const char* quoi, double a = 0, double b = 0)
{
    g_controles++;
    if (!bien) { g_fautes++; printf("ECHEC  %s (%.6g, %.6g)\n", quoi, a, b); }
}

static std::filesystem::path g_dossier;
static uint32_t g_numero;

static Reglages Neutre() { Reglages r{}; r.marque = Marque; r.version = VersionReglages; r.taille = sizeof r; r.actif = 1; r.plafond = -0.3f; return r; }
static Reglages Signer(Reglages r) { r.numero = ++g_numero; r.somme = Somme(r); return r; }
static void Ecrire(const void* p, size_t n, const wchar_t* nom = L"reglages.bin")
{
    // Une fois sur deux comme le fait AstraHub sans droits administrateur : le même fichier, réécrit sur place d'un seul bloc.
    static int tour;
    HANDLE h = ++tour % 2 ? CreateFileW((g_dossier / nom).c_str(), GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr) : INVALID_HANDLE_VALUE;
    LARGE_INTEGER taille{};
    if (h != INVALID_HANDLE_VALUE && GetFileSizeEx(h, &taille) && size_t(taille.QuadPart) == n)
    {
        DWORD ecrits = 0;
        Verifier(WriteFile(h, p, DWORD(n), &ecrits, nullptr) && ecrits == n, "reecriture sur place", GetLastError());
        CloseHandle(h);
        return;
    }
    if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
    // L'autre fois : écrit à côté, puis mis en place d'un coup.
    FILE* f = nullptr;
    if (_wfopen_s(&f, (g_dossier / L"reglages.tmp").c_str(), L"wb") != 0 || !f) { Verifier(false, "ecriture du reglage"); return; }
    fwrite(p, 1, n, f);
    fclose(f);
    BOOL bien = FALSE;
    for (int i = 0; i < 50 && !bien; i++) { bien = MoveFileExW((g_dossier / L"reglages.tmp").c_str(), (g_dossier / nom).c_str(), MOVEFILE_REPLACE_EXISTING); if (!bien) Sleep(2); }
    Verifier(bien, "mise en place du reglage", GetLastError());
}

/// Une sortie audio fictive, telle que Windows la présente à l'effet.
struct Sortie : IMMDevice, IMMDeviceCollection, IPropertyStore
{
    std::wstring id, guid;
    explicit Sortie(const wchar_t* g) : id(std::wstring(L"{0.0.0.00000000}.") + g), guid(g) {}
    STDMETHOD(QueryInterface)(REFIID, void** p) override { *p = nullptr; return E_NOINTERFACE; }
    STDMETHOD_(ULONG, AddRef)() override { return 2; }
    STDMETHOD_(ULONG, Release)() override { return 1; }
    STDMETHOD(Activate)(REFIID, DWORD, PROPVARIANT*, void**) override { return E_NOTIMPL; }
    STDMETHOD(OpenPropertyStore)(DWORD, IPropertyStore**) override { return E_NOTIMPL; }
    STDMETHOD(GetId)(LPWSTR* p) override { size_t n = (id.size() + 1) * 2; *p = (LPWSTR)CoTaskMemAlloc(n); std::memcpy(*p, id.c_str(), n); return S_OK; }
    STDMETHOD(GetState)(DWORD*) override { return E_NOTIMPL; }
    // Comme en vrai : d'autres appareils sont traversés, la sortie vient en dernier.
    STDMETHOD(GetCount)(UINT* n) override { *n = 3; return S_OK; }
    STDMETHOD(Item)(UINT i, IMMDevice** d) override { *d = i == 2 ? this : nullptr; return i == 2 ? S_OK : E_FAIL; }
    STDMETHOD(GetCount)(DWORD* n) override { *n = 1; return S_OK; }
    STDMETHOD(GetAt)(DWORD, PROPERTYKEY*) override { return E_NOTIMPL; }
    STDMETHOD(GetValue)(REFPROPERTYKEY k, PROPVARIANT* v) override
    {
        if (k.fmtid != PKEY_AudioEndpoint_GUID.fmtid || k.pid != PKEY_AudioEndpoint_GUID.pid) return E_FAIL;
        size_t n = (guid.size() + 1) * 2;
        v->vt = VT_LPWSTR; v->pwszVal = (LPWSTR)CoTaskMemAlloc(n);
        std::memcpy(v->pwszVal, guid.c_str(), n);
        return S_OK;
    }
    STDMETHOD(SetValue)(REFPROPERTYKEY, REFPROPVARIANT) override { return E_NOTIMPL; }
    STDMETHOD(Commit)() override { return S_OK; }
};

/// L'objet dans lequel audiodg.exe emboîte chaque effet (systemeffectwrapper) : il répond de l'identité et des compteurs, et
/// demande tout le reste à l'effet.
struct Enveloppe final : IUnknown
{
    LONG ref = 1;
    IUnknown* effet = nullptr;
    ~Enveloppe() { if (effet) effet->Release(); }
    STDMETHOD(QueryInterface)(REFIID iid, void** p) override
    {
        if (iid == __uuidof(IUnknown)) { *p = static_cast<IUnknown*>(this); AddRef(); return S_OK; }
        *p = nullptr;
        return effet ? effet->QueryInterface(iid, p) : E_NOINTERFACE;
    }
    STDMETHOD_(ULONG, AddRef)() override { return ++ref; }
    STDMETHOD_(ULONG, Release)() override { return --ref; }
};

struct Piste
{
    Enveloppe autour;
    IAudioProcessingObject* apo = nullptr;
    IAudioProcessingObjectRT* rt = nullptr;
    IAudioProcessingObjectConfiguration* config = nullptr;
    IAudioMediaType* format = nullptr;
    std::vector<float> tampon, autre;
    APO_CONNECTION_DESCRIPTOR de{}, vers{};
    float frequence; UINT32 voies; bool surPlace, bien = false;

    Piste(IClassFactory* f, float hz, UINT32 v, bool place, Sortie* sortie = nullptr, int maniere = 0) : frequence(hz), voies(v), surPlace(place)
    {
        // Comme Windows : l'effet est créé emboîté, puis ses trois interfaces sont demandées.
        if (FAILED(f->CreateInstance(&autour, __uuidof(IUnknown), (void**)&autour.effet))) return;
        if (FAILED(autour.effet->QueryInterface(__uuidof(IAudioProcessingObject), (void**)&apo))) return;
        apo->QueryInterface(__uuidof(IAudioProcessingObjectRT), (void**)&rt);
        apo->QueryInterface(__uuidof(IAudioProcessingObjectConfiguration), (void**)&config);
        APOInitSystemEffects2 init{};
        init.APOInit.cbSize = sizeof init; init.APOInit.clsid = CLSID_AstraSon; if (sortie && maniere == 0) init.pAPOEndpointProperties = sortie; else if (sortie) init.pDeviceCollection = sortie;
        if (FAILED(apo->Initialize(sizeof init, (BYTE*)&init))) return;
        UNCOMPRESSEDAUDIOFORMAT u{ Flottant, v, 4, 32, hz, v == 2 ? 3u : (1u << v) - 1 };
        if (FAILED(CreateAudioMediaTypeFromUncompressedAudioFormat(&u, &format))) return;
        IAudioMediaType* accepte = nullptr;
        if (apo->IsInputFormatSupported(nullptr, format, &accepte) != S_OK) return;
        if (accepte) accepte->Release();
        tampon.resize(size_t(4800) * v); autre.resize(tampon.size());
        de = { APO_CONNECTION_BUFFER_TYPE_EXTERNAL, (UINT_PTR)tampon.data(), 4800, format, APO_CONNECTION_DESCRIPTOR_SIGNATURE };
        vers = de;
        if (!place) vers.pBuffer = (UINT_PTR)autre.data();
        auto a = &de, b = &vers;
        HRESULT hr = config->LockForProcess(1, &a, 1, &b);
        bien = hr == S_OK;
        if (!bien) printf("ouverture refusee : 0x%08lX (%.0f Hz, %u voies)\n", (unsigned long)hr, hz, v);
    }
    ~Piste()
    {
        if (bien) config->UnlockForProcess();
        if (format) format->Release();
        if (config) config->Release();
        if (rt) rt->Release();
        if (apo) apo->Release();
    }
    UINT32 Passer(const float* son, float* sortie, UINT32 trames, UINT32 etat = BUFFER_VALID)
    {
        if (son) std::memcpy(tampon.data(), son, size_t(trames) * voies * 4);
        APO_CONNECTION_PROPERTY e{ de.pBuffer, trames, (APO_BUFFER_FLAGS)etat, APO_CONNECTION_PROPERTY_SIGNATURE }, s{ vers.pBuffer, 0, BUFFER_INVALID, APO_CONNECTION_PROPERTY_SIGNATURE };
        auto pe = &e, ps = &s;
        rt->APOProcess(1, &pe, 1, &ps);
        if (sortie) std::memcpy(sortie, (void*)vers.pBuffer, size_t(trames) * voies * 4);
        return s.u32BufferFlags;
    }
    std::vector<float> Tout(const std::vector<float>& son)
    {
        std::vector<float> r(son.size());
        UINT32 bloc = UINT32(frequence / 100);
        for (size_t t = 0; t < son.size() / voies; t += bloc) Passer(&son[t * voies], &r[t * voies], (UINT32)std::min<size_t>(bloc, son.size() / voies - t));
        return r;
    }
};

static std::vector<float> Sinus(double hz, double ampli, double frequence, UINT32 voies, double secondes)
{
    std::vector<float> r(size_t(frequence * secondes) * voies);
    for (size_t t = 0; t < r.size() / voies; t++) for (UINT32 v = 0; v < voies; v++) r[t * voies + v] = float(ampli * std::sin(2 * Pi * hz * t / frequence));
    return r;
}
static float Crete(const std::vector<float>& s, size_t depuis = 0) { float m = 0; for (size_t i = depuis; i < s.size(); i++) m = std::max(m, std::fabs(s[i])); return m; }
static double Db(double x) { return 20 * std::log10(x + 1e-30); }

/// L'effet vit dans l'objet d'un autre : identité, compteurs, fin de vie, et création par Windows lui-même (CoCreateInstance).
static void Emboiter(IClassFactory* f, HRESULT(WINAPI* libre)())
{
    IUnknown* u = nullptr; IAudioProcessingObject* apo = nullptr; IAudioProcessingObjectRT* rt = nullptr; IAudioProcessingObjectConfiguration* config = nullptr;
    {
        Enveloppe e;
        Verifier(f->CreateInstance(&e, __uuidof(IAudioProcessingObject), (void**)&apo) == E_NOINTERFACE && !apo, "emboite : seule l'identite propre est donnee");
        Verifier(f->CreateInstance(&e, __uuidof(IUnknown), (void**)&e.effet) == S_OK && e.effet, "emboite : creation acceptee");
        if (!e.effet) return;
        Verifier(e.ref == 1, "emboite : l'effet ne retient pas l'objet de Windows");
        Verifier(e.effet->QueryInterface(__uuidof(IAudioProcessingObject), (void**)&apo) == S_OK && e.effet->QueryInterface(__uuidof(IAudioProcessingObjectRT), (void**)&rt) == S_OK
            && e.effet->QueryInterface(__uuidof(IAudioProcessingObjectConfiguration), (void**)&config) == S_OK && e.ref == 4, "emboite : les trois interfaces demandees par Windows");
        for (IUnknown* i : { (IUnknown*)apo, (IUnknown*)rt, (IUnknown*)config })
        {
            Verifier(i->QueryInterface(__uuidof(IUnknown), (void**)&u) == S_OK && u == static_cast<IUnknown*>(&e), "emboite : l'identite est celle de Windows");
            u->Release();
        }
        IAudioSystemEffects* fx = nullptr; IAudioSystemEffects2* fx2 = nullptr; void* rien = nullptr;
        Verifier(rt->QueryInterface(__uuidof(IAudioSystemEffects), (void**)&fx) == S_OK && apo->QueryInterface(__uuidof(IAudioSystemEffects2), (void**)&fx2) == S_OK, "emboite : effet reconnu comme effet de sortie");
        Verifier(apo->QueryInterface(__uuidof(IClassFactory), &rien) == E_NOINTERFACE && !rien, "emboite : interface inconnue refusee");
        for (IUnknown* i : { (IUnknown*)apo, (IUnknown*)rt, (IUnknown*)config, (IUnknown*)fx, (IUnknown*)fx2 }) if (i) i->Release();
        Verifier(e.ref == 1, "emboite : compteurs justes");
        Verifier(libre() == S_FALSE, "emboite : module garde tant que l'effet vit");
    }
    Verifier(f->CreateInstance(nullptr, __uuidof(IAudioProcessingObject), (void**)&apo) == S_OK && apo->Release() == 0, "seul : cree puis detruit");

    // La même chose par COM, comme dans audiodg.exe, sans rien écrire dans le registre : le module est déclaré par un manifeste.
    auto manifeste = g_dossier / L"essai.manifest";
    std::ofstream(manifeste) << R"(<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0"><assemblyIdentity type="win32" name="AstraHub.Son.Essai" version="1.0.0.0"/>
<file name="AstraSon.dll"><comClass clsid="{B3A7F0C2-6E1D-4C58-9A44-7D2E90C1A5F6}" threadingModel="Both"/></file></assembly>)";
    ACTCTXW c{ sizeof c };
    c.lpSource = manifeste.c_str();
    HANDLE contexte = CreateActCtxW(&c);
    ULONG_PTR jeton = 0;
    Verifier(contexte != INVALID_HANDLE_VALUE && ActivateActCtx(contexte, &jeton), "manifeste de l'essai");
    if (contexte == INVALID_HANDLE_VALUE) return;
    {
        Enveloppe e;
        HRESULT hr = CoCreateInstance(CLSID_AstraSon, &e, CLSCTX_INPROC_SERVER, __uuidof(IUnknown), (void**)&e.effet);
        Verifier(hr == S_OK && e.effet, "emboite par Windows (CoCreateInstance)", double(hr));
    }
    DeactivateActCtx(0, jeton);
    ReleaseActCtx(contexte);
}

int wmain(int n, wchar_t** a)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    if (n < 2) return 2;
    g_dossier = std::filesystem::temp_directory_path() / (L"astrason-essai-" + std::to_wstring(GetCurrentProcessId()));
    std::filesystem::create_directories(g_dossier);
    std::filesystem::copy_file(a[1], g_dossier / L"AstraSon.dll", std::filesystem::copy_options::overwrite_existing);
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    // Un blocage est un échec, pas une attente sans fin.
    std::thread([] { Sleep(90000); printf("ECHEC  bloque depuis 90 s\n"); TerminateProcess(GetCurrentProcess(), 3); }).detach();
    HMODULE m = LoadLibraryW((g_dossier / L"AstraSon.dll").c_str());
    if (!m) { printf("module refuse : %lu\n", GetLastError()); return 1; }
    auto classe = (HRESULT(WINAPI*)(REFCLSID, REFIID, void**))GetProcAddress(m, "DllGetClassObject");
    auto libre = (HRESULT(WINAPI*)())GetProcAddress(m, "DllCanUnloadNow");
    auto essai = (int(*)(const Reglages*, UINT32, float, UINT32, float*, UINT32, float*))GetProcAddress(m, "AstraSonEssai");
    IClassFactory* f = nullptr;
    Verifier(classe && libre && essai, "entrees du module");
    Verifier(classe(CLSID_AstraSon, __uuidof(IClassFactory), (void**)&f) == S_OK && f, "fabrique");
    void* rien = nullptr;
    Verifier(classe(__uuidof(IUnknown), __uuidof(IClassFactory), &rien) == CLASS_E_CLASSNOTAVAILABLE, "autre classe refusee");
    Emboiter(f, libre);
    std::mt19937 hasard(7);
    std::uniform_real_distribution<float> bruit(-1, 1);

    // 1) Sans réglage, le son traverse au bit près, simplement retardé, dans tous les formats.
    for (float hz : { 44100.f, 48000.f, 96000.f, 192000.f })
        for (UINT32 v : { 1u, 2u, 6u, 8u })
            for (bool place : { true, false })
            {
                Piste p(f, hz, v, place);
                Verifier(p.bien, "format accepte", hz, v);
                if (!p.bien) continue;
                std::vector<float> son(size_t(hz / 5) * v);
                for (auto& x : son) x = bruit(hasard);
                auto s = p.Tout(son);
                HNSTIME attente = 0; p.apo->GetLatency(&attente);
                size_t retard = size_t(std::lround(attente * hz / 1e7)) * v;
                Verifier(attente > 10000 && attente < 16000, "retard d'environ 1,5 ms", double(attente) / 10000, 1.5);
                bool pareil = true;
                for (size_t i = retard; i < son.size(); i++) pareil &= s[i] == son[i - retard];
                Verifier(pareil, "son intact sans reglage", hz, v);
            }
    { Piste p(f, 48000, 18, true); if (p.bien) { std::vector<float> son(480 * 18, .5f), s(son.size()); p.Passer(son.data(), s.data(), 480); Verifier(s == son, "18 voies : le son passe tel quel"); } }

    // 2) Amplificateur : +12 dB sur un son faible, exactement, sur toutes les voies.
    auto r = Neutre(); r.ampli = 12; r = Signer(r); Ecrire(&r, sizeof r);
    {
        Piste p(f, 48000, 2, true);
        auto s = p.Tout(Sinus(1000, 0.1, 48000, 2, 1));
        Verifier(std::fabs(Db(Crete(s, 48000) / 0.1) - 12) < 0.05, "amplificateur +12 dB", Db(Crete(s, 48000) / 0.1), 12);
    }
    // 3) Limiteur : plafond jamais dépassé, même avec un son déjà au maximum amplifié de 18 dB ; pas de grésillement.
    auto x = Neutre(); x.ampli = 18; x = Signer(x);
    double plafond = Lineaire(-0.3);
    for (float hz : { 44100.f, 48000.f, 192000.f })
    {
        std::vector<float> son(size_t(hz) * 2);
        for (size_t t = 0; t < son.size() / 2; t++)
        {
            float e = (t / 997) % 3 == 0 ? bruit(hasard) : (t % 1301 == 0 ? 1.f : (t / 60 % 2 ? 1.f : -1.f) * ((t / 4000) % 2 ? 1 : 0.02f));
            son[t * 2] = e; son[t * 2 + 1] = -e * 0.5f;
        }
        essai(&x, sizeof x, hz, 2, son.data(), UINT32(son.size() / 2), nullptr);
        Verifier(Crete(son) <= plafond * (1 + 1e-6), "plafond respecte", Crete(son), plafond);
        Verifier(Crete(son) > plafond * 0.98, "plafond atteint", Crete(son), plafond);
    }
    {
        auto son = Sinus(1000, 0.9, 48000, 2, 2);
        essai(&x, sizeof x, 48000, 2, son.data(), 96000, nullptr);
        // Distorsion : tout ce qui n'est pas le 1 kHz d'origine, sur la dernière seconde.
        double c = 0, d = 0, total = 0;
        for (size_t t = 48000; t < 96000; t++) { double v = son[t * 2]; c += v * std::cos(2 * Pi * 1000 * t / 48000); d += v * std::sin(2 * Pi * 1000 * t / 48000); total += v * v; }
        double pur = 2 * (c * c + d * d) / 48000, reste = std::sqrt(std::max(0.0, total - pur) / total);
        Verifier(reste < 0.01, "distorsion du limiteur sous 1 %", reste * 100, 1);
        printf("limiteur : son deja fort pousse de 18 dB, crete %.3f, distorsion %.3f %%\n", Crete(son, 96000), reste * 100);
    }
    // 4) Égaliseur : la réponse mesurée suit la courbe calculée.
    for (float hz : { 44100.f, 48000.f, 96000.f })
    {
        auto e = Neutre(); e.nombre = 6;
        Filtre liste[] = { { 1, 120, -7, .71f }, { 0, 300, -3, 1 }, { 0, 2500, 6, 1.2f }, { 0, 4500, 5, 1.4f }, { 2, 12000, -2, .71f }, { 0, 62, 4, 1.41f } };
        std::copy(std::begin(liste), std::end(liste), e.filtres);
        e = Signer(e);
        std::vector<float> son(1 << 16); son[0] = 0.25f;
        essai(&e, sizeof e, hz, 1, son.data(), UINT32(son.size()), nullptr);
        for (double q : { 25., 60., 120., 300., 1000., 2500., 4500., 8000., 15000. })
        {
            std::complex<double> somme = 0, z = std::polar(1.0, -2 * Pi * q / hz), k = 1, attendu = 1;
            for (float v : son) { somme += double(v) * k; k *= z; }
            for (auto& l : liste) { auto b = Biquad::De(l, hz); attendu *= (b.b0 + b.b1 * z + b.b2 * z * z) / (1.0 + b.a1 * z + b.a2 * z * z); }
            Verifier(std::fabs(Db(std::abs(somme) / 0.25) - Db(std::abs(attendu))) < 0.05, "courbe de l'egaliseur", Db(std::abs(somme) / 0.25), Db(std::abs(attendu)));
        }
    }
    // 5) Volume régulier : les bruits faibles remontent, les sons forts descendent, le souffle reste où il est.
    for (auto [niveau, bas, haut] : { std::tuple{ -45., 10., 15. }, { -20., -2., 3. }, { -3., -14., -5. }, { -80., -.1, .1 } })
    {
        auto g = Neutre(); g.regulier = 1; g = Signer(g);
        auto son = Sinus(400, Lineaire(niveau), 48000, 2, 4);
        essai(&g, sizeof g, 48000, 2, son.data(), 192000, nullptr);
        double ecart = Db(Crete(son, 192000 * 2 - 9600)) - niveau;
        Verifier(ecart >= bas && ecart <= haut, "volume regulier", niveau, ecart);
        printf("volume regulier : un son a %.0f dB bouge de %+.1f dB\n", niveau, ecart);
    }
    // 6) Réglage changé pendant le son : pris en compte en direct, sans clic ; fichiers abîmés refusés.
    {
        Piste p(f, 48000, 2, true);
        auto son = Sinus(200, 0.1, 48000, 2, 0.01);
        auto attendre = [&](double voulu, const char* quoi)
        {
            float avant = 0, avant2 = 0; double saut = 0, crete = 0; bool premier = true; size_t t = 0;
            for (int bloc = 0; bloc < 60; bloc++)
            {
                std::vector<float> s(960), e(960);
                for (int i = 0; i < 480; i++, t++) e[i * 2] = e[i * 2 + 1] = float(0.1 * std::sin(2 * Pi * 200 * t / 48000));
                p.Passer(e.data(), s.data(), 480);
                crete = 0;
                for (int i = 0; i < 480; i++) { float v = s[i * 2]; if (!premier) saut = std::max(saut, double(std::fabs(v - 2 * avant + avant2))); if (bloc > 1) premier = false; avant2 = avant; avant = v; crete = std::max(crete, double(std::fabs(v))); }
                Sleep(5);
            }
            Verifier(std::fabs(Db(crete / 0.1) - voulu) < 0.1, quoi, Db(crete / 0.1), voulu);
            Verifier(saut < 0.001, "aucun clic pendant le changement", saut, 0.001);
        };
        attendre(12, "reglage lu a l'ouverture");
        auto b = Neutre(); b.ampli = 3; b = Signer(b);
        std::thread([&] { Sleep(100); Ecrire(&b, sizeof b); }).detach();
        attendre(3, "reglage change en direct");
        auto faux = b; faux.ampli = 18; Ecrire(&faux, sizeof faux); attendre(3, "somme fausse refusee");
        Ecrire(&b, sizeof b - 4); attendre(3, "fichier tronque refuse");
        std::vector<char> long1(sizeof b + 1); std::memcpy(long1.data(), &b, sizeof b); Ecrire(long1.data(), long1.size()); attendre(3, "fichier trop long refuse");
        faux = b; faux.ampli = NAN; faux.somme = Somme(faux); Ecrire(&faux, sizeof faux); attendre(3, "valeur impossible refusee");
        faux = b; faux.ampli = 60; faux.somme = Somme(faux); Ecrire(&faux, sizeof faux); attendre(3, "valeur trop forte refusee");
        faux = b; faux.nombre = 4000000; faux.somme = Somme(faux); Ecrire(&faux, sizeof faux); attendre(3, "nombre de filtres impossible refuse");
        auto coupe = Neutre(); coupe.actif = 0; coupe = Signer(coupe); Ecrire(&coupe, sizeof coupe); attendre(0, "moteur coupe");
        // État publié : la sortie, le numéro du réglage appliqué et le compteur avancent.
        HANDLE c = OpenFileMappingW(FILE_MAP_READ, FALSE, L"Global\\AstraHub.Son"); if (!c) c = OpenFileMappingW(FILE_MAP_READ, FALSE, L"Local\\AstraHub.Son");
        auto vue = c ? (const uint32_t*)MapViewOfFile(c, FILE_MAP_READ, 0, 0, 0) : nullptr;
        Verifier(vue && vue[0] == Marque && vue[2] == 16, "etat publie");
        if (vue) { Verifier(vue[4] == 1 && vue[5] == 48000 && vue[6] == 2 && vue[7] == g_numero, "etat : sortie et reglage", vue[7], g_numero); UnmapViewOfFile(vue); }
        if (c) CloseHandle(c);
    }
    // Chaque sortie a son propre volume : le casque ne reçoit jamais l'amplification des enceintes.
    {
        const wchar_t *casque = L"{11111111-2222-3333-4444-555555555555}", *enceintes = L"{aaaaaaaa-BBBB-cccc-dddd-eeeeeeeeeeee}";
        auto commun = Neutre(); commun = Signer(commun); Ecrire(&commun, sizeof commun);
        auto a1 = Neutre(); a1.ampli = 2; a1 = Signer(a1); Ecrire(&a1, sizeof a1, (std::wstring(casque) + L".bin").c_str());
        auto a2 = Neutre(); a2.ampli = 12; a2 = Signer(a2); Ecrire(&a2, sizeof a2, (std::wstring(enceintes) + L".bin").c_str());
        Sortie s1(casque), s2(enceintes), s3(L"{99999999-2222-3333-4444-555555555555}"), s4(L"..\\..\\{1111-2222-3333-4444-5555555555555}");
        Piste p1(f, 48000, 2, true, &s1), p2(f, 48000, 2, true, &s2, 1), p3(f, 48000, 2, true, &s3), p4(f, 48000, 2, true, &s4);
        auto gain = [&](Piste& p) { auto s = p.Tout(Sinus(1000, .1, 48000, 2, .3)); return Db(Crete(s, 14400) / .1); };
        double g1 = gain(p1), g2 = gain(p2), g3 = gain(p3), g4 = gain(p4);
        Verifier(std::fabs(g1 - 2) < .05 && std::fabs(g2 - 12) < .05, "reglage propre a chaque sortie", g1, g2);
        Verifier(std::fabs(g3) < .05 && std::fabs(g4) < .05, "sortie inconnue : reglage commun", g3, g4);
        a1.ampli = 5; a1 = Signer(a1); Ecrire(&a1, sizeof a1, (std::wstring(casque) + L".bin").c_str());
        Sleep(150);
        g1 = gain(p1); g2 = gain(p2);
        Verifier(std::fabs(g1 - 5) < .05 && std::fabs(g2 - 12) < .05, "une sortie change, l'autre non", g1, g2);
    }
    // 7) Silence : la fin du son sort, puis plus rien ; sons impossibles absorbés.
    r = Neutre(); r.ampli = 6; r.nombre = 1; r.filtres[0] = { 1, 60, 6, .71f }; r = Signer(r); Ecrire(&r, sizeof r);
    {
        Piste p(f, 48000, 2, true);
        std::vector<float> s(960), son(960, 0.2f), poison(960, INFINITY);
        p.Passer(son.data(), s.data(), 480);
        UINT32 etat = BUFFER_VALID; int blocs = 0;
        while (etat != BUFFER_SILENT && blocs < 500) { etat = p.Passer(nullptr, s.data(), 480, BUFFER_SILENT); blocs++; }
        Verifier(blocs >= 100 && blocs <= 110, "silence rendu apres la resonance", blocs, 101);
        poison[3] = NAN; p.Passer(poison.data(), s.data(), 480);
        for (int i = 0; i < 100; i++) p.Passer(son.data(), s.data(), 480);
        Verifier(std::isfinite(s[0]) && std::fabs(s[959]) > 0.1f && std::fabs(s[959]) < 1, "son impossible absorbe", s[959]);
        Verifier(p.Passer(nullptr, nullptr, 480, BUFFER_INVALID) == BUFFER_INVALID, "tampon invalide transmis");
    }
    // 8) Coût : 8 voies, 22 filtres, volume régulier et limiteur.
    r = Neutre(); r.ampli = 12; r.regulier = .5f; r.nombre = 22;
    for (uint32_t i = 0; i < r.nombre; i++) r.filtres[i] = { 0, 40.f * std::pow(1.3f, float(i)), 2, 1.4f };
    r = Signer(r); Ecrire(&r, sizeof r);
    for (UINT32 v : { 2u, 8u })
    {
        Piste p(f, 48000, v, true);
        std::vector<float> son(480 * v); for (auto& q : son) q = bruit(hasard) * .5f;
        LARGE_INTEGER h, t0, t1; QueryPerformanceFrequency(&h);
        double total = 0, pire = 0;
        for (int i = 0; i < 1000; i++) { QueryPerformanceCounter(&t0); p.Passer(son.data(), nullptr, 480); QueryPerformanceCounter(&t1); double us = (t1.QuadPart - t0.QuadPart) * 1e6 / h.QuadPart; total += us; pire = std::max(pire, us); }
        printf("cout : %u voies, tout allume, %.0f us pour 10 ms de son (%.1f %% d'un coeur), pire %.0f us\n", v, total / 1000, total / 1000 / 100, pire);
        Verifier(total / 1000 < 2000, "cout raisonnable", total / 1000, 2000);
    }
    // 9) Ouvertures et fermetures en désordre, réglages réécrits pendant ce temps : ni plantage, ni fuite.
    {
        auto tour = [&] { Piste p(f, 48000, 2, true); std::vector<float> son(960, .1f); for (int i = 0; i < 4; i++) p.Passer(son.data(), nullptr, 480); };
        for (int i = 0; i < 20; i++) tour();
        DWORD avant = 0, apres = 0; GetProcessHandleCount(GetCurrentProcess(), &avant);
        std::atomic<bool> stop{ false };
        std::thread plume([&] { while (!stop) { auto q = Neutre(); q.ampli = float(g_numero % 12); q = Signer(q); Ecrire(&q, sizeof q); Sleep(2); } });
        std::vector<std::thread> fils;
        for (int i = 0; i < 4; i++) fils.emplace_back([&] { for (int k = 0; k < 120; k++) tour(); });
        for (auto& t : fils) t.join();
        stop = true; plume.join();
        GetProcessHandleCount(GetCurrentProcess(), &apres);
        Verifier(apres <= avant + 8, "aucune fuite", avant, apres);
    }
    f->Release();
    Verifier(libre() == S_OK, "module liberable a la fin");
    FreeLibrary(m);
    std::error_code e; std::filesystem::remove_all(g_dossier, e);
    printf("%d controles, %d en echec\n", g_controles, g_fautes);
    return g_fautes ? 1 : 0;
}
