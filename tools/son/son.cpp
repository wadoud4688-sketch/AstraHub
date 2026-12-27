// Moteur de son d'AstraHub : un effet audio de Windows (« APO »), chargé par le moteur audio (audiodg.exe) sur les sorties où
// AstraHub l'a branché. C'est l'interface officielle des effets de Windows : le son est traité sur place, avant la carte son,
// pour tous les programmes, sans pilote ni sortie virtuelle.
//
// Les réglages viennent d'un petit fichier de taille fixe à côté de ce module, un par sortie (« {identifiant}.bin »), sinon
// « reglages.bin » : tout ce qui n'est pas exactement attendu est refusé. L'état (niveaux, sortie, activité) est publié dans une mémoire partagée en lecture seule.
#include <initguid.h>
#include <windows.h>
#include <atomic>
#include <mmdeviceapi.h>
#include <audioenginebaseapo.h>
#include <baseaudioprocessingobject.h>
#include <sddl.h>
#include <xmmintrin.h>
#include <pmmintrin.h>
#include <new>
#include <string>
#include "moteur.h"

using namespace astra;

// {B3A7F0C2-6E1D-4C58-9A44-7D2E90C1A5F6}
DEFINE_GUID(CLSID_AstraSon, 0xb3a7f0c2, 0x6e1d, 0x4c58, 0x9a, 0x44, 0x7d, 0x2e, 0x90, 0xc1, 0xa5, 0xf6);
// {5D0C2B7E-93F4-4B1A-8E60-1F7A3CD84E29} : effet annoncé à Windows (page « Améliorations audio »)
DEFINE_GUID(Effet_AstraSon, 0x5d0c2b7e, 0x93f4, 0x4b1a, 0x8e, 0x60, 0x1f, 0x7a, 0x3c, 0xd8, 0x4e, 0x29);

static HMODULE g_module;
static std::atomic<long> g_objets{ 0 };

// ───────────── État publié ─────────────
constexpr uint32_t Places = 16;
#pragma pack(push, 8)
struct Place
{
    std::atomic<uint32_t> prise;               // 0 libre, 1 occupée
    uint32_t frequence, voies, numero;         // numéro du réglage réellement appliqué
    std::atomic<uint64_t> trames;              // compteur de son traité : il avance tant que Windows appelle le moteur
    std::atomic<uint64_t> instant;             // GetTickCount64 du dernier bloc
    float entree, sortie, retenue, regulier;
    wchar_t point[96];                         // identifiant Windows de la sortie
};
struct Etat { uint32_t marque, version, places, processus; Place place[Places]; };
static_assert(sizeof(Reglages) == 428 && sizeof(Place) == 240 && offsetof(Place, point) == 48 && sizeof(Etat) == 16 + 240 * Places, "lu tel quel par SoundEngine.cs");
#pragma pack(pop)

/// Partagé par toutes les instances du module : la mémoire d'état et le fil qui surveille les fichiers de réglages.
class Commun
{
public:
    static Commun& Un() { static Commun c; return c; }

    void Entrer(class Son* s);
    void Sortir(class Son* s);

    Place* Reserver(const wchar_t* point, uint32_t frequence, uint32_t voies)
    {
        if (!_etat) return nullptr;
        for (auto& p : _etat->place)
        {
            uint32_t libre = 0;
            if (!p.prise.compare_exchange_strong(libre, 2)) continue;
            p.frequence = frequence; p.voies = voies; p.numero = 0; p.trames = 0; p.instant = 0;
            p.entree = p.sortie = 0; p.retenue = p.regulier = 1;
            wcsncpy_s(p.point, point, _TRUNCATE);
            p.prise = 1;
            return &p;
        }
        return nullptr;
    }

private:
    /// Gardé jusqu'à la fin du moteur audio : une place peut encore être rendue après la dernière fermeture.
    void Ouvrir()
    {
        if (_etat) return;
        // Lecture pour tous, écriture pour le seul moteur audio : un autre programme peut regarder, pas mentir.
        SECURITY_ATTRIBUTES sa{ sizeof sa, nullptr, FALSE };
        ConvertStringSecurityDescriptorToSecurityDescriptorW(L"D:(A;;GA;;;OW)(A;;GA;;;SY)(A;;GR;;;BA)(A;;GR;;;BU)", SDDL_REVISION_1, &sa.lpSecurityDescriptor, nullptr);
        _carte = CreateFileMappingW(INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE, 0, sizeof(Etat), L"Global\\AstraHub.Son");
        if (!_carte) _carte = CreateFileMappingW(INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE, 0, sizeof(Etat), L"Local\\AstraHub.Son");   // essais, hors du moteur audio
        bool neuve = _carte && GetLastError() != ERROR_ALREADY_EXISTS;
        if (sa.lpSecurityDescriptor) LocalFree(sa.lpSecurityDescriptor);
        if (!_carte) return;
        _etat = static_cast<Etat*>(MapViewOfFile(_carte, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(Etat)));
        if (!_etat) { CloseHandle(_carte); _carte = nullptr; return; }
        if (neuve) { _etat->marque = Marque; _etat->version = 1; _etat->places = Places; }
        else if (_etat->processus != GetCurrentProcessId())
        {
            // Mémoire gardée ouverte par AstraHub après l'arrêt du moteur audio précédent : ses places ne servent plus.
            HANDLE ancien = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, _etat->processus);
            DWORD code = 0;
            bool vivant = ancien ? GetExitCodeProcess(ancien, &code) && code == STILL_ACTIVE : GetLastError() == ERROR_ACCESS_DENIED;
            if (ancien) CloseHandle(ancien);
            if (!vivant) for (auto& p : _etat->place) p.prise = 0;
        }
        _etat->processus = GetCurrentProcessId();
    }

    /// Réglage de cette sortie, ou à défaut le réglage commun. Faux : rien de valable, l'ancien réglage reste.
    bool Lire(const std::wstring& sortie, Reglages& r) const
    {
        return (!sortie.empty() && LireFichier(sortie + L".bin", r)) || LireFichier(L"reglages.bin", r);
    }

    bool LireFichier(const std::wstring& nom, Reglages& r) const
    {
        HANDLE f = INVALID_HANDLE_VALUE;
        for (int i = 0; i < 5; i++)
        {
            f = CreateFileW((_dossier + L"\\" + nom).c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
            if (f != INVALID_HANDLE_VALUE || GetLastError() != ERROR_SHARING_VIOLATION) break;
            Sleep(10);                                              // en cours d'écriture
        }
        if (f == INVALID_HANDLE_VALUE) return false;
        Reglages lu{};
        BYTE surplus;
        DWORD lus = 0, trop = 0;
        BOOL bien = ReadFile(f, &lu, sizeof lu, &lus, nullptr) && ReadFile(f, &surplus, 1, &trop, nullptr);
        CloseHandle(f);
        if (!bien || trop != 0 || !Valable(lu, lus)) return false;
        r = lu;
        return true;
    }

    void Distribuer();

    struct Mission { Commun* commun; HANDLE fin, avis; };

    static DWORD WINAPI Fil(void* mission)
    {
        auto [c, fin, avis] = *static_cast<Mission*>(mission);
        delete static_cast<Mission*>(mission);
        HANDLE quoi[2] = { fin, avis };
        while (true)
        {
            // Sans avis possible (dossier refusé), un coup d'œil par seconde.
            DWORD n = avis != INVALID_HANDLE_VALUE ? WaitForMultipleObjects(2, quoi, FALSE, INFINITE) : WaitForSingleObject(fin, 1000);
            if (n == WAIT_OBJECT_0 || n == WAIT_FAILED) break;
            if (n == WAIT_OBJECT_0 + 1) FindNextChangeNotification(avis);
            c->Distribuer();
        }
        if (avis != INVALID_HANDLE_VALUE) FindCloseChangeNotification(avis);
        return 0;
    }

    SRWLOCK _liste = SRWLOCK_INIT;
    std::wstring _dossier;
    HANDLE _fil = nullptr, _fin = nullptr, _carte = nullptr;
    Etat* _etat = nullptr;
    class Son* _sons[64]{};
    int _nombre = 0;
};

// ───────────── L'effet ─────────────
static const CRegAPOProperties<1> g_fiche(CLSID_AstraSon, L"AstraHub Son", L"AstraHub", 1, 0, __uuidof(IAudioProcessingObject),
    APO_FLAG(APO_FLAG_SAMPLESPERFRAME_MUST_MATCH | APO_FLAG_FRAMESPERSECOND_MUST_MATCH | APO_FLAG_BITSPERSAMPLE_MUST_MATCH | APO_FLAG_INPLACE));

class Son final : public CBaseAudioProcessingObject, public IAudioSystemEffects2
{
public:
    /// Windows ne crée jamais un effet seul : il l'emboîte dans un objet à lui (« agrégation » COM, systemeffectwrapper dans
    /// audiodg.exe). Les compteurs et les interfaces passent alors par cet objet ; un module qui le refuse n'est pas chargé, sans un mot.
    explicit Son(IUnknown* dehors) : CBaseAudioProcessingObject(g_fiche), _dehors(dehors ? dehors : &_dedans) { g_objets++; }

    IUnknown* Dedans() { return &_dedans; }

    // IUnknown
    STDMETHOD(QueryInterface)(REFIID iid, void** ppv) override { return _dehors->QueryInterface(iid, ppv); }
    STDMETHOD_(ULONG, AddRef)() override { return _dehors->AddRef(); }
    STDMETHOD_(ULONG, Release)() override { return _dehors->Release(); }

    /// Les interfaces de l'effet lui-même, quel que soit l'objet qui l'entoure.
    HRESULT Chercher(REFIID iid, void** ppv)
    {
        if (iid == __uuidof(IAudioProcessingObject)) *ppv = static_cast<IAudioProcessingObject*>(this);
        else if (iid == __uuidof(IAudioProcessingObjectRT)) *ppv = static_cast<IAudioProcessingObjectRT*>(this);
        else if (iid == __uuidof(IAudioProcessingObjectConfiguration)) *ppv = static_cast<IAudioProcessingObjectConfiguration*>(this);
        else if (iid == __uuidof(IAudioSystemEffects)) *ppv = static_cast<IAudioSystemEffects*>(this);
        else if (iid == __uuidof(IAudioSystemEffects2)) *ppv = static_cast<IAudioSystemEffects2*>(this);
        else { *ppv = nullptr; return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }

    // IAudioProcessingObject
    STDMETHOD(Initialize)(UINT32 taille, BYTE* donnees) override
    {
        if ((taille == 0) != (donnees == nullptr)) return E_INVALIDARG;
        if (m_bIsInitialized) return APOERR_ALREADY_INITIALIZED;
        _point.clear();
        _sortie.clear();
        // Sur quelle sortie est-on ? Windows le dit dans les propriétés de la sortie ; à défaut, dans la liste des appareils traversés.
        if (taille >= sizeof(APOInitSystemEffects))
        {
            auto a = reinterpret_cast<APOInitSystemEffects*>(donnees);
            if (a->APOInit.clsid == CLSID_AstraSon && a->pAPOEndpointProperties)
            {
                PROPVARIANT v;
                PropVariantInit(&v);
                if (SUCCEEDED(a->pAPOEndpointProperties->GetValue(PKEY_AudioEndpoint_GUID, &v)) && v.vt == VT_LPWSTR && v.pwszVal) Situer(v.pwszVal);
                PropVariantClear(&v);
            }
        }
        if (_sortie.empty() && taille >= sizeof(APOInitSystemEffects2))
        {
            auto a = reinterpret_cast<APOInitSystemEffects2*>(donnees);
            UINT nombre = 0;
            if (a->APOInit.clsid == CLSID_AstraSon && a->pDeviceCollection && SUCCEEDED(a->pDeviceCollection->GetCount(&nombre)))
                for (UINT i = nombre; i > 0 && _sortie.empty(); i--)
                {
                    IMMDevice* appareil = nullptr;
                    LPWSTR id = nullptr;
                    if (FAILED(a->pDeviceCollection->Item(i - 1, &appareil)) || !appareil) continue;
                    if (SUCCEEDED(appareil->GetId(&id)) && id && wcsncmp(id, Rendu, wcslen(Rendu)) == 0) Situer(id);
                    if (id) CoTaskMemFree(id);
                    appareil->Release();
                }
        }
        m_bIsInitialized = true;
        return S_OK;
    }

    STDMETHOD(GetLatency)(HNSTIME* temps) override
    {
        if (!temps) return E_POINTER;
        *temps = m_bIsLocked ? HNSTIME(10000000.0 * (_moteur.Avance() - 1) / _frequence) : 0;
        return S_OK;
    }

    // IAudioProcessingObjectConfiguration
    STDMETHOD(LockForProcess)(UINT32 nEntrees, APO_CONNECTION_DESCRIPTOR** entrees, UINT32 nSorties, APO_CONNECTION_DESCRIPTOR** sorties) override
    {
        HRESULT hr = CBaseAudioProcessingObject::LockForProcess(nEntrees, entrees, nSorties, sorties);
        if (FAILED(hr)) return hr;
        _voies = GetSamplesPerFrame();
        _frequence = GetFramesPerSecond();
        _traite = _voies <= MaxVoies && _frequence >= 8000 && _frequence <= 384000;
        if (_traite)
        {
            Commun::Un().Entrer(this);
            _place = Commun::Un().Reserver(_point.c_str(), uint32_t(_frequence), _voies);
            _pret = true;
        }
        return S_OK;
    }

    STDMETHOD(UnlockForProcess)() override
    {
        Quitter();
        return CBaseAudioProcessingObject::UnlockForProcess();
    }

    STDMETHOD(Reset)() override { if (_traite && !m_bIsLocked) _moteur.Vider(); return CBaseAudioProcessingObject::Reset(); }

    // IAudioProcessingObjectRT : le fil audio de Windows
    STDMETHOD_(void, APOProcess)(UINT32, APO_CONNECTION_PROPERTY** entrees, UINT32, APO_CONNECTION_PROPERTY** sorties) override
    {
        auto& e = *entrees[0];
        auto& s = *sorties[0];
        auto de = reinterpret_cast<const float*>(e.pBuffer);
        auto vers = reinterpret_cast<float*>(s.pBuffer);
        UINT32 trames = e.u32ValidFrameCount;
        s.u32ValidFrameCount = trames;
        if (e.u32BufferFlags == BUFFER_INVALID) { s.u32BufferFlags = BUFFER_INVALID; return; }
        bool muet = e.u32BufferFlags == BUFFER_SILENT;
        if (!_traite)
        {
            if (!muet && de != vers) std::memcpy(vers, de, size_t(trames) * _voies * sizeof(float));
            s.u32BufferFlags = e.u32BufferFlags;
            return;
        }
        // Nombres minuscules arrondis à zéro : sinon la fin d'un son coûte cent fois plus cher au processeur.
        unsigned avant = _mm_getcsr();
        _MM_SET_FLUSH_ZERO_MODE(_MM_FLUSH_ZERO_ON);
        _MM_SET_DENORMALS_ZERO_MODE(_MM_DENORMALS_ZERO_ON);
        bool resonnait = _moteur.Resonne();
        _moteur.Traiter(muet ? nullptr : de, vers, trames);
        _mm_setcsr(avant);
        s.u32BufferFlags = muet && !resonnait ? BUFFER_SILENT : BUFFER_VALID;
        if (auto p = _place)
        {
            auto m = _moteur.Lues();
            // Crêtes tenues un instant, pour qu'AstraHub, qui lit 30 fois par seconde, n'en manque aucune.
            p->entree = std::max(m.entree, p->entree * 0.93f);
            p->sortie = std::max(m.sortie, p->sortie * 0.93f);
            p->retenue = std::min(m.retenue, p->retenue + (1 - p->retenue) * 0.07f);
            p->regulier = m.regulier;
            p->numero = _moteur.Numero();
            p->instant.store(GetTickCount64(), std::memory_order_relaxed);
            p->trames.fetch_add(trames, std::memory_order_relaxed);
        }
    }

    // IAudioSystemEffects2 : l'effet s'annonce, il n'est jamais caché
    STDMETHOD(GetEffectsList)(LPGUID* effets, UINT* nombre, HANDLE) override
    {
        if (!effets || !nombre) return E_POINTER;
        *effets = static_cast<LPGUID>(CoTaskMemAlloc(sizeof(GUID)));
        if (!*effets) { *nombre = 0; return E_OUTOFMEMORY; }
        **effets = Effet_AstraSon;
        *nombre = 1;
        return S_OK;
    }

    const std::wstring& Sortie() const { return _sortie; }
    void Commencer(const Reglages& r) { _reglages = r; _moteur.Preparer(_frequence, _voies, Recette::De(r, _frequence)); }
    void Appliquer(const Reglages& r)
    {
        if (std::memcmp(&r, &_reglages, sizeof r) == 0) return;
        _reglages = r;
        _moteur.Deposer(Recette::De(r, _frequence));
    }

private:
    ~Son() { Quitter(); g_objets--; }

    static constexpr const wchar_t* Rendu = L"{0.0.0.00000000}.";      // début de l'identifiant d'une sortie

    void Situer(const std::wstring& id)
    {
        _sortie = Identifiant(id);
        _point = _sortie.empty() ? L"" : Rendu + _sortie;
    }

    /// « {0.0.0.00000000}.{…} » → « {…} ». Vide si la forme n'est pas exactement celle de Windows : ce nom devient un fichier.
    static std::wstring Identifiant(const std::wstring& point)
    {
        auto i = point.rfind(L'{');
        if (i == std::wstring::npos || point.size() - i != 38 || point.back() != L'}') return {};
        auto id = point.substr(i);
        for (size_t k = 1; k < 37; k++)
        {
            bool tiret = k == 9 || k == 14 || k == 19 || k == 24;
            if (tiret ? id[k] != L'-' : !iswxdigit(id[k])) return {};
        }
        return id;
    }

    void Quitter()
    {
        if (!_pret) return;
        _pret = false;
        Commun::Un().Sortir(this);
        if (auto p = _place) { _place = nullptr; p->prise = 0; }
    }

    /// L'identité propre de l'effet : c'est elle que tient l'objet de Windows, et elle seule compte les références de l'effet.
    class Interieur final : public IUnknown
    {
    public:
        explicit Interieur(Son& s) : _son(s) {}
        STDMETHOD(QueryInterface)(REFIID iid, void** ppv) override
        {
            if (!ppv) return E_POINTER;
            if (iid != __uuidof(IUnknown)) return _son.Chercher(iid, ppv);
            *ppv = static_cast<IUnknown*>(this);
            AddRef();
            return S_OK;
        }
        STDMETHOD_(ULONG, AddRef)() override { return InterlockedIncrement(&_ref); }
        STDMETHOD_(ULONG, Release)() override { ULONG n = InterlockedDecrement(&_ref); if (n == 0) delete &_son; return n; }
    private:
        Son& _son;
        LONG _ref = 1;
    };

    Interieur _dedans{ *this };
    IUnknown* const _dehors;                    // sans référence : c'est lui qui nous tient
    std::wstring _point, _sortie;
    Reglages _reglages{};
    float _frequence = 48000;
    UINT32 _voies = 2;
    bool _traite = false, _pret = false;
    Place* _place = nullptr;
    Moteur _moteur;
};

void Commun::Entrer(Son* s)
{
    AcquireSRWLockExclusive(&_liste);
    if (_nombre == 0)
    {
        wchar_t chemin[MAX_PATH]{};
        GetModuleFileNameW(g_module, chemin, MAX_PATH);
        _dossier = chemin;
        _dossier.resize(_dossier.find_last_of(L'\\'));
        Ouvrir();
        // La surveillance commence avant la première lecture : aucun changement ne passe entre les deux.
        HANDLE avis = FindFirstChangeNotificationW(_dossier.c_str(), FALSE, FILE_NOTIFY_CHANGE_LAST_WRITE | FILE_NOTIFY_CHANGE_SIZE | FILE_NOTIFY_CHANGE_FILE_NAME);
        _fin = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        auto mission = new (std::nothrow) Mission{ this, _fin, avis };
        _fil = _fin && mission ? CreateThread(nullptr, 0, Fil, mission, 0, nullptr) : nullptr;
        if (!_fil) { delete mission; if (avis != INVALID_HANDLE_VALUE) FindCloseChangeNotification(avis); }
    }
    // Préparé sous le verrou : aucun réglage ne peut arriver entre la lecture et l'inscription.
    Reglages r{};
    Lire(s->Sortie(), r);
    s->Commencer(r);
    if (_nombre < int(std::size(_sons))) _sons[_nombre++] = s;
    ReleaseSRWLockExclusive(&_liste);
}

void Commun::Sortir(Son* s)
{
    HANDLE fil = nullptr, fin = nullptr;
    AcquireSRWLockExclusive(&_liste);
    for (int i = 0; i < _nombre; i++) if (_sons[i] == s) { _sons[i] = _sons[--_nombre]; _sons[_nombre] = nullptr; break; }
    if (_nombre == 0) { fil = _fil; fin = _fin; _fil = _fin = nullptr; }
    ReleaseSRWLockExclusive(&_liste);
    if (fin) SetEvent(fin);
    if (fil) { WaitForSingleObject(fil, INFINITE); CloseHandle(fil); }
    if (fin) CloseHandle(fin);
}

void Commun::Distribuer()
{
    AcquireSRWLockShared(&_liste);
    for (int i = 0; i < _nombre; i++)
    {
        Reglages r{};
        if (Lire(_sons[i]->Sortie(), r)) _sons[i]->Appliquer(r);
    }
    ReleaseSRWLockShared(&_liste);
}

// ───────────── Fabrique et entrées du module ─────────────
class Fabrique final : public IClassFactory
{
public:
    STDMETHOD(QueryInterface)(REFIID iid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (iid != __uuidof(IUnknown) && iid != __uuidof(IClassFactory)) { *ppv = nullptr; return E_NOINTERFACE; }
        *ppv = static_cast<IClassFactory*>(this);
        return S_OK;
    }
    STDMETHOD_(ULONG, AddRef)() override { return 2; }
    STDMETHOD_(ULONG, Release)() override { return 1; }
    STDMETHOD(CreateInstance)(IUnknown* dehors, REFIID iid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (dehors && iid != __uuidof(IUnknown)) return E_NOINTERFACE;      // règle de COM : l'objet qui emboîte demande l'identité propre
        auto s = new (std::nothrow) Son(dehors);
        if (!s) return E_OUTOFMEMORY;
        auto dedans = s->Dedans();
        HRESULT hr = dedans->QueryInterface(iid, ppv);
        dedans->Release();
        return hr;
    }
    STDMETHOD(LockServer)(BOOL garder) override { garder ? g_objets++ : g_objets--; return S_OK; }
};
static Fabrique g_fabrique;

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** ppv) { return clsid == CLSID_AstraSon ? g_fabrique.QueryInterface(iid, ppv) : CLASS_E_CLASSNOTAVAILABLE; }
STDAPI DllCanUnloadNow() { return g_objets == 0 ? S_OK : S_FALSE; }

/// Contrôles d'AstraHub : passe un son dans le moteur, sans rien demander à Windows. Rend le retard en échantillons, ou -1.
extern "C" __declspec(dllexport) int AstraSonEssai(const Reglages* r, UINT32 taille, float frequence, UINT32 voies, float* son, UINT32 trames, float* mesures)
{
    if (!r || !son || voies == 0 || voies > MaxVoies || taille != sizeof(Reglages) || !Valable(*r, taille)) return -1;
    auto m = new (std::nothrow) Moteur();
    if (!m) return -1;
    m->Preparer(frequence, voies, Recette::De(*r, frequence));
    for (UINT32 t = 0; t < trames; t += 480) m->Traiter(son + size_t(t) * voies, son + size_t(t) * voies, std::min<UINT32>(480, trames - t));
    if (mesures) { auto x = m->Lues(); mesures[0] = x.entree; mesures[1] = x.sortie; mesures[2] = x.retenue; mesures[3] = x.regulier; }
    int retard = int(m->Avance()) - 1;
    delete m;
    return retard;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD raison, void*)
{
    if (raison == DLL_PROCESS_ATTACH) { g_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
