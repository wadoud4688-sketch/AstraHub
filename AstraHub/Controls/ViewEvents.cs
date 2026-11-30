using System.Windows;

namespace AstraHub.Controls;

public static class ViewEvents
{
    /// <summary>
    /// Abonne une page à un événement d'un service seulement pendant qu'elle est affichée : désabonnement quand
    /// elle quitte l'écran (changement d'onglet, changement de thème), réabonnement quand elle revient.
    /// Évite qu'une page masquée ou remplacée continue de recevoir des mises à jour et reste en mémoire.
    /// </summary>
    public static void Bind<T>(this FrameworkElement view, Action<T> add, Action<T> remove, T handler) where T : Delegate
    {
        bool attached = false;
        void Attach() { if (!attached) { add(handler); attached = true; } }
        void Detach() { if (attached) { remove(handler); attached = false; } }
        view.Loaded += (_, _) => Attach();
        view.Unloaded += (_, _) => Detach();
        if (view.IsLoaded) Attach();
    }
}
