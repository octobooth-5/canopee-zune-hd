namespace GitHubZune
{
    internal static class Snapshot
    {
        internal const string Scope = "AXA France";
        internal const string Stamp = "hors ligne";
        internal static readonly FeedItem[] Items = new FeedItem[]
        {
            new FeedItem(false, true, "Issue ouverte", "D\u00e9mo #1", "Ajouter un indicateur de chargement",
                "Exemple", "2026-01-01", "Donn\u00e9e fictive pour la d\u00e9mo hors ligne."),
            new FeedItem(false, false, "Issue ferm\u00e9e", "D\u00e9mo #2", "Corriger le contraste des libell\u00e9s",
                "Exemple", "2026-01-02", "Donn\u00e9e fictive pour la d\u00e9mo hors ligne."),
            new FeedItem(true, true, "PR ouverte", "D\u00e9mo #3", "Documenter les composants du formulaire",
                "Exemple", "2026-01-03", "Donn\u00e9e fictive pour la d\u00e9mo hors ligne."),
            new FeedItem(true, false, "PR fusionn\u00e9e", "D\u00e9mo #4", "Harmoniser les marges des boutons",
                "Exemple", "2026-01-04", "Donn\u00e9e fictive pour la d\u00e9mo hors ligne."),
        };
    }
}
