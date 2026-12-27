// Traitement du son d'AstraHub : égaliseur, volume régulier, amplificateur et limiteur. Aucun appel à Windows ici : ce
// fichier se teste seul (essai.cpp), et tourne tel quel dans le moteur audio de Windows (son.cpp).
//
// Le fil audio ne réserve jamais de mémoire et n'attend jamais : tout est dimensionné d'avance, un nouveau réglage lui est
// déposé dans une case qu'il prend quand elle est libre, et les deux réglages se fondent l'un dans l'autre en 25 ms.
#pragma once
#include <algorithm>
#include <atomic>
#include <cfloat>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace astra {

constexpr uint32_t Marque = 0x4E4F5341;        // « ASON »
constexpr uint32_t VersionReglages = 1;
constexpr uint32_t MaxFiltres = 24;
constexpr uint32_t MaxVoies = 16;
constexpr uint32_t MaxAvance = 512;            // anticipation du limiteur, en échantillons (1,5 ms à 192 kHz = 288)
constexpr double Pi = 3.14159265358979323846;

#pragma pack(push, 4)
struct Filtre { uint32_t type; float hz, gain, q; };               // 0 cloche, 1 plateau grave, 2 plateau aigu
struct Reglages
{
    uint32_t marque, version, taille, numero;
    uint32_t actif;                            // 0 : le son traverse sans être touché
    float ampli;                               // amplificateur, en dB (0 à 18)
    float pre;                                 // compensation de l'égaliseur, en dB (-40 à 6)
    float regulier;                            // volume régulier, de 0 à 1
    float plafond;                             // niveau jamais dépassé, en dB (-12 à 0)
    uint32_t nombre;
    Filtre filtres[MaxFiltres];
    uint32_t somme;                            // FNV-1a de tout ce qui précède
};
#pragma pack(pop)

inline uint32_t Somme(const Reglages& r)
{
    uint32_t h = 2166136261u;
    auto p = reinterpret_cast<const uint8_t*>(&r);
    for (size_t i = 0; i < offsetof(Reglages, somme); i++) h = (h ^ p[i]) * 16777619u;
    return h;
}

inline bool Dans(float v, float bas, float haut) { return std::isfinite(v) && v >= bas && v <= haut; }

/// Un fichier abîmé, tronqué ou écrit par un autre programme est refusé en bloc : le son garde le réglage d'avant.
inline bool Valable(const Reglages& r, size_t lus)
{
    if (lus != sizeof(Reglages) || r.marque != Marque || r.version != VersionReglages || r.taille != sizeof(Reglages)) return false;
    if (r.somme != Somme(r) || r.actif > 1 || r.nombre > MaxFiltres) return false;
    if (!Dans(r.ampli, 0, 18) || !Dans(r.pre, -40, 6) || !Dans(r.regulier, 0, 1) || !Dans(r.plafond, -12, 0)) return false;
    for (uint32_t i = 0; i < r.nombre; i++)
        if (r.filtres[i].type > 2 || !Dans(r.filtres[i].hz, 10, 24000) || !Dans(r.filtres[i].gain, -30, 30) || !Dans(r.filtres[i].q, 0.1f, 20)) return false;
    return true;
}

inline double Lineaire(double db) { return std::pow(10.0, db / 20); }

/// Filtre du second ordre (formules RBJ, les mêmes que la courbe dessinée dans AstraHub).
struct Biquad
{
    double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;

    static Biquad De(const Filtre& f, double frequence)
    {
        Biquad r;
        if (f.gain == 0 || f.hz >= frequence * 0.49) return r;
        double a = std::pow(10.0, f.gain / 40.0), w = 2 * Pi * f.hz / frequence, c = std::cos(w), al = std::sin(w) / (2 * f.q), s = 2 * std::sqrt(a) * al;
        double b0, b1, b2, a0, a1, a2;
        if (f.type == 1)
        {
            b0 = a * ((a + 1) - (a - 1) * c + s); b1 = 2 * a * ((a - 1) - (a + 1) * c); b2 = a * ((a + 1) - (a - 1) * c - s);
            a0 = (a + 1) + (a - 1) * c + s; a1 = -2 * ((a - 1) + (a + 1) * c); a2 = (a + 1) + (a - 1) * c - s;
        }
        else if (f.type == 2)
        {
            b0 = a * ((a + 1) + (a - 1) * c + s); b1 = -2 * a * ((a - 1) + (a + 1) * c); b2 = a * ((a + 1) + (a - 1) * c - s);
            a0 = (a + 1) - (a - 1) * c + s; a1 = 2 * ((a - 1) - (a + 1) * c); a2 = (a + 1) - (a - 1) * c - s;
        }
        else
        {
            b0 = 1 + al * a; b1 = -2 * c; b2 = 1 - al * a;
            a0 = 1 + al / a; a1 = -2 * c; a2 = 1 - al / a;
        }
        r.b0 = b0 / a0; r.b1 = b1 / a0; r.b2 = b2 / a0; r.a1 = a1 / a0; r.a2 = a2 / a0;
        return r;
    }
};

/// Un réglage prêt à l'emploi pour une fréquence donnée. Préparé hors du fil audio.
struct Recette
{
    bool actif = false;
    double entree = 1, ampli = 1, plafond = 1, regulier = 0;
    uint32_t nombre = 0, numero = 0;
    Filtre source[MaxFiltres]{};
    Biquad filtre[MaxFiltres]{};

    static Recette De(const Reglages& r, double frequence)
    {
        Recette x;
        x.actif = r.actif != 0;
        x.numero = r.numero;
        x.plafond = Lineaire(r.plafond);
        if (!x.actif) return x;
        x.entree = Lineaire(r.pre);
        x.ampli = Lineaire(r.ampli);
        x.regulier = r.regulier;
        for (uint32_t i = 0; i < r.nombre && i < MaxFiltres; i++)
        {
            if (r.filtres[i].gain == 0) continue;
            x.source[x.nombre] = r.filtres[i];
            x.filtre[x.nombre++] = Biquad::De(r.filtres[i], frequence);
        }
        return x;
    }
};

/// Ce que montre AstraHub : niveaux à l'entrée et à la sortie, et ce que le limiteur retient.
struct Mesures { float entree = 0, sortie = 0, retenue = 1, regulier = 1; };

class Moteur
{
public:
    /// Hors du fil audio, avant le premier son.
    void Preparer(double frequence, uint32_t voies, const Recette& depart)
    {
        _frequence = frequence;
        _voies = std::min(voies, MaxVoies);
        _avance = std::clamp<uint32_t>(uint32_t(std::lround(frequence * 0.0015)), 8, MaxAvance);
        _fondu = std::max<uint32_t>(1, uint32_t(frequence * 0.025));
        _remontee = 1 - std::exp(-1 / (frequence * 0.12));
        _attaque = 1 - std::exp(-double(Pas) / (frequence * 0.012));
        _relache = 1 - std::exp(-double(Pas) / (frequence * 0.35));
        _recette[0] = depart;
        _case = Recette{};
        _pleine.store(false);
        Vider();
    }

    void Vider()
    {
        std::memset(_etat, 0, sizeof _etat);
        std::memset(_retard, 0, sizeof _retard);
        for (auto& g : _lisse) g = 1;
        _tenu = 1; _cumul = _avance; _tete = 0; _enCours = 0; _reste = 0; _silence = Queue();
        _debut = _fin = 0; _rang = 0;
        _energie = 0; _nivelle = _nivelleCible = 1; _pasRestant = 0; _creteBloc = 0;
        _mesures = {};
    }

    uint32_t Avance() const { return _avance; }

    /// Depuis un autre fil : dépose un nouveau réglage. Le fil audio le prend au bloc suivant.
    void Deposer(const Recette& r)
    {
        while (_verrou.test_and_set(std::memory_order_acquire)) { }
        _case = r;
        _pleine.store(true, std::memory_order_release);
        _verrou.clear(std::memory_order_release);
    }

    uint32_t Numero() const { return _recette[_enCours].numero; }
    Mesures Lues() const { return _mesures; }

    /// Vrai tant qu'il reste du son dans les filtres et le retard : le bloc doit être rendu même si l'entrée est muette.
    bool Resonne() const { return _silence < Queue(); }

    /// Traite des échantillons entrelacés. L'entrée et la sortie peuvent être le même tampon ; entree nul = silence.
    void Traiter(const float* entree, float* sortie, uint32_t trames)
    {
        Prendre();
        float maxE = 0, maxS = 0, minG = 1;
        for (uint32_t t = 0; t < trames; t++)
        {
            double x[MaxVoies], y[MaxVoies];
            float crete = 0;
            for (uint32_t v = 0; v < _voies; v++)
            {
                float e = entree ? entree[t * _voies + v] : 0;
                if (!std::isfinite(e)) e = 0;                       // un programme fautif ne doit pas bloquer les filtres
                x[v] = e;
                crete = std::max(crete, std::fabs(e));
            }
            maxE = std::max(maxE, crete);
            _silence = crete > 1e-7f ? 0 : std::min(_silence + 1, Queue());

            if (_reste > 0)
            {
                // Fondu entre l'ancien et le nouveau réglage : aucun clic quand on bouge un curseur.
                double z[MaxVoies];
                std::memcpy(z, x, sizeof z);
                Egaliser(_enCours, x);
                Egaliser(1 - _enCours, z);
                double part = double(_reste) / _fondu;
                for (uint32_t v = 0; v < _voies; v++) x[v] += (z[v] - x[v]) * part;
                _reste--;
            }
            else Egaliser(_enCours, x);

            Reguler(x);
            Limiter(x, y, minG);
            for (uint32_t v = 0; v < _voies; v++)
            {
                float s = float(y[v]);
                maxS = std::max(maxS, std::fabs(s));
                sortie[t * _voies + v] = s;
            }
        }
        _mesures = { maxE, maxS, minG, float(_nivelle) };
    }

private:
    static constexpr uint32_t Pas = 16;                             // le niveau moyen est suivi tous les 16 échantillons
    uint32_t Queue() const { return uint32_t(_frequence); }         // une seconde : les filtres graves finissent de résonner

    void Prendre()
    {
        if (_reste > 0 || !_pleine.load(std::memory_order_acquire)) return;
        if (_verrou.test_and_set(std::memory_order_acquire)) return;   // en cours d'écriture : au prochain bloc
        int suivant = 1 - _enCours;
        _recette[suivant] = _case;
        _pleine.store(false, std::memory_order_relaxed);
        _verrou.clear(std::memory_order_release);
        // Un filtre qui garde sa place garde sa mémoire : pas de trou dans les graves.
        for (uint32_t f = 0; f < MaxFiltres; f++)
        {
            auto &a = _recette[_enCours], &n = _recette[suivant];
            bool meme = f < a.nombre && f < n.nombre && a.source[f].type == n.source[f].type && a.source[f].hz == n.source[f].hz;
            for (uint32_t v = 0; v < MaxVoies; v++)
                for (int k = 0; k < 2; k++) _etat[suivant][v][f][k] = meme ? _etat[_enCours][v][f][k] : 0;
        }
        _enCours = suivant;
        _reste = _fondu;
    }

    void Egaliser(int quel, double* x)
    {
        const Recette& r = _recette[quel];
        for (uint32_t v = 0; v < _voies; v++)
        {
            double s = x[v] * r.entree;
            for (uint32_t f = 0; f < r.nombre; f++)
            {
                const Biquad& b = r.filtre[f];
                double* e = _etat[quel][v][f];
                double o = b.b0 * s + e[0];
                e[0] = b.b1 * s - b.a1 * o + e[1];
                e[1] = b.b2 * s - b.a2 * o;
                s = o;
            }
            x[v] = s * r.ampli;
        }
    }

    /// Volume régulier : les bruits faibles remontent, les explosions descendent. Sous -60 dB, rien n'est remonté (souffle).
    void Reguler(double* x)
    {
        double force = _recette[_enCours].regulier;
        double somme = 0;
        for (uint32_t v = 0; v < _voies; v++) somme = std::max(somme, x[v] * x[v]);
        _creteBloc += somme;
        if (_pasRestant == 0)
        {
            double moyen = _creteBloc / Pas;
            _creteBloc = 0;
            _energie += (moyen - _energie) * (moyen > _energie ? _attaque : _relache);
            double cible = 1;
            if (force > 0)
            {
                double ampli = 20 * std::log10(_recette[_enCours].ampli);
                double niveau = 10 * std::log10(_energie + 1e-12) - ampli;      // niveau avant l'amplificateur
                double ecart = -20 - niveau;
                double gain = ecart > 0 ? std::min(ecart * 0.6, 14.0) : std::max(ecart * 0.6, -14.0);
                if (niveau < -50) gain *= std::clamp((niveau + 65) / 15, 0.0, 1.0);
                cible = Lineaire(gain * force);
            }
            _nivelleCible = cible;
            _pasRestant = Pas;
        }
        _pasRestant--;
        if (_nivelle != _nivelleCible)
        {
            _nivelle += (_nivelleCible - _nivelle) / 64;
            if (std::fabs(_nivelle - _nivelleCible) < 1e-7) _nivelle = _nivelleCible;
        }
        if (_nivelle != 1) for (uint32_t v = 0; v < _voies; v++) x[v] *= _nivelle;
    }

    /// Limiteur à anticipation : il voit venir les pointes 1,5 ms d'avance et baisse le son juste ce qu'il faut. Le plafond
    /// n'est jamais dépassé, donc jamais de saturation, et le même gain vaut pour toutes les voies (l'image ne bouge pas).
    void Limiter(const double* x, double* y, float& minG)
    {
        double crete = 0;
        for (uint32_t v = 0; v < _voies; v++) crete = std::max(crete, std::fabs(x[v]));
        const Recette& r = _recette[_enCours];
        double plafond = r.actif || _reste > 0 ? r.plafond : DBL_MAX;    // au repos, le son passe sans être touché
        double voulu = crete > plafond ? plafond / crete : 1;

        // Plus petit gain voulu sur la fenêtre (file monotone).
        while (_fin != _debut && _file[(_fin + Taille - 1) % Taille].gain >= voulu) _fin = (_fin + Taille - 1) % Taille;
        _file[_fin] = { voulu, _rang };
        _fin = (_fin + 1) % Taille;
        if (_rang - _file[_debut].rang >= _avance) _debut = (_debut + 1) % Taille;
        double bas = _file[_debut].gain;
        _rang++;

        _tenu = bas < _tenu ? bas : std::min(1.0, _tenu + (bas - _tenu) * _remontee);
        if (_tenu > 1 - 1e-9) _tenu = 1;
        _cumul += _tenu - _lisse[_tete];
        _lisse[_tete] = _tenu;
        double gain = std::min(1.0, _cumul / _avance);
        if (_tete == 0 && _tenu == 1 && gain > 1 - 1e-9) { bool plein = true; for (uint32_t i = 0; i < _avance && plein; i++) plein = _lisse[i] == 1; if (plein) { _cumul = _avance; gain = 1; } }

        // Le son sort avec « avance - 1 » échantillons de retard : le gain est déjà en place quand la pointe arrive.
        uint32_t lecture = (_tete + 1) % _avance;
        for (uint32_t v = 0; v < _voies; v++)
        {
            _retard[_tete][v] = x[v];
            y[v] = _retard[lecture][v] * gain;
        }
        _tete = lecture;
        minG = std::min(minG, float(gain));
    }

    static constexpr uint32_t Taille = MaxAvance + 2;
    struct Pointe { double gain; uint64_t rang; };

    double _frequence = 48000;
    uint32_t _voies = 2, _avance = 72, _fondu = 1200;
    double _remontee = 0, _attaque = 0, _relache = 0;
    Recette _recette[2], _case;
    std::atomic<bool> _pleine{ false };
    std::atomic_flag _verrou = ATOMIC_FLAG_INIT;
    double _etat[2][MaxVoies][MaxFiltres][2]{};
    double _retard[MaxAvance][MaxVoies]{};
    double _lisse[MaxAvance]{};
    Pointe _file[Taille]{};
    uint32_t _debut = 0, _fin = 0, _tete = 0, _reste = 0, _silence = 0, _pasRestant = 0;
    uint64_t _rang = 0;
    int _enCours = 0;
    double _tenu = 1, _cumul = 0, _energie = 0, _nivelle = 1, _nivelleCible = 1, _creteBloc = 0;
    Mesures _mesures;
};

}
