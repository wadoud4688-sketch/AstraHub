using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Profil « Fidèle » pour un écran. Hdr : true activer, false couper, null laisser tel quel. WideGamut : couleurs plus
/// larges que le sRGB (la gestion automatique des couleurs de Windows les ramène au sRGB des jeux SDR). Why : ce qui est
/// choisi et pourquoi. Advice : réglages à reporter dans l'étalonnage HDR des jeux (null en SDR).
/// Peak / Black / FullFrame : luminances annoncées par l'écran (EDID) ; Calibrated : crête de l'étalonnage HDR de Windows.
/// </summary>
public sealed record FidelityPlan(string Screen, HdrDisplay? Display, bool? Hdr, bool WideGamut, List<string> Why, string? Advice,
    double? Peak, double? Black, double? FullFrame, double? Calibrated, string Calibration, double? P3, bool Oled)
{
    /// <summary>L'écran sera (ou restera) en SDR avec ce profil.</summary>
    public bool Sdr => Hdr == false || Hdr == null && Display?.Active != true;
}

/// <summary>
/// Profil « Fidèle » : l'image la plus proche de ce que les développeurs ont étalonné. AstraHub ne mesure pas l'écran (il
/// faudrait une sonde) : il se fie à ce que l'écran annonce (EDID) et à l'étalonnage HDR de Windows s'il existe. Règles :
///  • HDR seulement si l'écran peut vraiment le montrer (600 nits et plus, ou noirs profonds type OLED dès 400 nits) ;
///    sur un écran HDR d'entrée de gamme, le HDR des jeux est écrasé et délavé : le SDR est plus fidèle ;
///  • aucune retouche d'image (gamma, contraste, couleurs, température d'origine ; étalonnage de Windows conservé) ;
///  • en SDR sur un écran à large gamut : gestion automatique des couleurs de Windows, qui affiche le sRGB des jeux tel
///    quel au lieu de l'étirer (couleurs sursaturées) ;
///  • en HDR : HDR automatique de Windows coupé (il invente un HDR que les jeux SDR n'ont pas) ;
///  • netteté Radeon coupée (le pilote ajoute un filtre que l'image d'origine n'a pas).
/// </summary>
public static class PictureFidelity
{
    public const double TrueHdrNits = 600, DeepBlackNits = 0.005, OledHdrNits = 400;
    /// <summary>Blanc de référence des contenus HDR (ITU-R BT.2408).</summary>
    public const double PaperWhiteNits = 203;

    public static readonly double[][] Srgb = { new[] { 0.64, 0.33 }, new[] { 0.30, 0.60 }, new[] { 0.15, 0.06 } };
    public static readonly double[][] P3 = { new[] { 0.68, 0.32 }, new[] { 0.265, 0.69 }, new[] { 0.15, 0.06 } };

    /// <param name="range">Valeurs DXGI, si l'écran n'annonce rien dans son EDID.</param>
    /// <param name="calibrated">Crête de l'étalonnage HDR de Windows (application « Étalonnage HDR ») et nom du profil.</param>
    public static FidelityPlan Analyze(HdrDisplay? d, EdidInfo? e, HdrRange? range = null, double? calibrated = null, string calibration = "")
    {
        var why = new List<string>();
        if (d == null) return new FidelityPlan("Écran", null, null, false, new() { "Aucun écran actif détecté : rien n'est changé." }, null, null, null, null, null, "", null, false);
        string screen = e?.Model is { Length: > 0 } m ? m : d.Name;
        double? peak = e?.MaxNits ?? (range is { Peak: > 80 } ? range.Peak : null);
        double? black = e?.MaxNits != null ? e.MinNits : range?.Min;
        double? full = e?.MaxAverageNits ?? (range is { FullFrame: > 80 } ? range.FullFrame : null);
        bool oled = black is double b && b <= DeepBlackNits && peak != null;
        double[][]? panel = e != null ? new[] { e.Red, e.Green, e.Blue }
            : range != null && range.Red[1] > 0.01 ? new[] { new double[] { range.Red[0], range.Red[1] }, new double[] { range.Green[0], range.Green[1] }, new double[] { range.Blue[0], range.Blue[1] } } : null;
        double? p3 = panel == null ? null : Coverage(panel, P3);
        double? srgbArea = panel == null ? null : Area(panel) / Area(Srgb);
        bool wide = p3 is >= 0.85 || srgbArea is >= 1.15;

        bool? hdr;
        if (!d.Supported)
        {
            hdr = null;
            why.Add("Écran SDR : l'image reste en SDR, comme les jeux la prévoient sur un écran classique.");
        }
        else if (peak is not double top)
        {
            hdr = null;
            why.Add("L'écran n'annonce pas sa luminosité HDR : le HDR est laissé tel quel.");
        }
        else if (top >= TrueHdrNits || oled && top >= OledHdrNits)
        {
            hdr = true;
            why.Add($"Vrai HDR : {top:0} nits annoncés{(oled ? ", noirs profonds (OLED)" : "")}. Le HDR montre les jeux tels que leurs développeurs les ont étalonnés.");
        }
        else
        {
            hdr = false;
            why.Add($"HDR d'entrée de gamme ({top:0} nits{(oled ? "" : ", noirs grisâtres")}) : le HDR des jeux y serait écrasé et délavé. Le SDR est plus fidèle sur cet écran.");
        }
        why.Add("Aucune retouche : gamma, contraste, couleurs et blanc d'origine. Ni AstraHub ni le pilote AMD ne modifient l'image (netteté Radeon coupée).");

        var plan = new FidelityPlan(screen, d, hdr, wide, why, null, peak, black, full, calibrated, calibration, p3, oled);
        string gamut = p3 is double c ? $" (≈ {Math.Min(c, 1) * 100:0} % du DCI-P3)" : "";
        if (plan.Sdr && wide)
            why.Add(d.WideSupported
                ? $"Écran à large gamut{gamut} : gestion automatique des couleurs de Windows activée, les couleurs SDR des jeux sont affichées telles que prévues au lieu d'être sursaturées."
                : $"Écran à large gamut{gamut} : en SDR, les couleurs restent un peu plus saturées que prévu (Windows ne propose pas ici la gestion automatique des couleurs). Le mode sRGB du moniteur, s'il en a un, les corrige.");
        if (plan.Sdr) return plan;

        why.Add("HDR automatique de Windows coupé : les jeux SDR restent tels que prévus.");
        if (calibrated is double cal)
            why.Add($"Votre étalonnage HDR de Windows « {calibration} » ({cal:0} nits) est conservé : c'est lui que Windows transmet aux jeux.");
        double? target = calibrated ?? peak;
        if (target is double t)
        {
            string source = calibrated != null
                ? peak is double p && Math.Abs(p - t) > 50 ? $" (votre étalonnage Windows ; l'écran annonce {p:0} nits)" : " (votre étalonnage Windows)"
                : " (annoncée par l'écran)";
            plan = plan with
            {
                Advice = $"Luminosité maximale {Math.Round(t / 10) * 10:0} nits{source} · blanc papier / interface {PaperWhiteNits:0} nits (référence BT.2408) · point noir au plus bas"
                    + (oled ? " (noir parfait)" : "") + "."
            };
        }
        return plan;
    }

    // ───────────── Gamut (CIE xy) ─────────────
    private static double Area(double[][] t) =>
        Math.Abs((t[1][0] - t[0][0]) * (t[2][1] - t[0][1]) - (t[2][0] - t[0][0]) * (t[1][1] - t[0][1])) / 2;

    /// <summary>Part du gamut de référence couverte par le triangle de l'écran (0..1).</summary>
    public static double Coverage(double[][] panel, double[][] reference)
    {
        if (Area(panel) < 0.01) return 0;
        // Sutherland–Hodgman : le triangle de référence découpé par chaque côté du triangle de l'écran.
        bool ccw = Cross(panel[0], panel[1], panel[2]) > 0;
        var poly = reference.ToList();
        for (int i = 0; i < 3 && poly.Count > 0; i++)
        {
            double[] a = panel[i], b = panel[(i + 1) % 3];
            bool Inside(double[] p) => ccw ? Cross(a, b, p) >= 0 : Cross(a, b, p) <= 0;
            var next = new List<double[]>();
            for (int j = 0; j < poly.Count; j++)
            {
                double[] cur = poly[j], prev = poly[(j + poly.Count - 1) % poly.Count];
                bool ci = Inside(cur), pi = Inside(prev);
                if (ci) { if (!pi) next.Add(Intersect(prev, cur, a, b)); next.Add(cur); }
                else if (pi) next.Add(Intersect(prev, cur, a, b));
            }
            poly = next;
        }
        return poly.Count < 3 ? 0 : PolyArea(poly) / Area(reference);
    }

    private static double Cross(double[] a, double[] b, double[] p) => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);

    private static double[] Intersect(double[] p1, double[] p2, double[] a, double[] b)
    {
        double a1 = p2[1] - p1[1], b1 = p1[0] - p2[0], c1 = a1 * p1[0] + b1 * p1[1];
        double a2 = b[1] - a[1], b2 = a[0] - b[0], c2 = a2 * a[0] + b2 * a[1];
        double det = a1 * b2 - a2 * b1;
        return Math.Abs(det) < 1e-12 ? p2 : new[] { (b2 * c1 - b1 * c2) / det, (a1 * c2 - a2 * c1) / det };
    }

    private static double PolyArea(List<double[]> p)
    {
        double s = 0;
        for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a[0] * b[1] - b[0] * a[1]; }
        return Math.Abs(s) / 2;
    }
}
