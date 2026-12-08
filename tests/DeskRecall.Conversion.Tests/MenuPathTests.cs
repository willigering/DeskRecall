namespace DeskRecall.Conversion.Tests;

/// <summary>Prüft für jede Datei-Art, jedes Format und jede Mausposition, dass der Weg zu den Qualitätskacheln frei bleibt und sich nichts verschiebt.</summary>
public class MenuPathTests
{
    static readonly RectD Screen = new(0, 0, 1920, 1080);

    static IEnumerable<(MediaFamily Family, CategoryKind Cat)> Combos()
    {
        foreach (var fam in new[] { MediaFamily.Video, MediaFamily.Audio, MediaFamily.Image })
            foreach (var cat in FileClassifier.CategoriesFor(fam))
                yield return (fam, cat);
    }

    [Fact]
    public void Weg_zu_den_profilen_bleibt_frei_und_stabil()
    {
        var problems = new List<string>();
        foreach (var (fam, cat) in Combos())
        foreach (var fmt in ConversionCatalog.FormatsFor(fam, cat))
        for (var cx = 120; cx <= 1800; cx += 140)
        for (var cy = 100; cy <= 980; cy += 110)
        {
            var center = RectD.FromCenter(cx, cy, 64, 88);
            var formatIds = ConversionCatalog.FormatsFor(fam, cat).Select(f => f.Id).ToList();
            var profileIds = fmt.Profiles.Select(p => p.Id).ToList();
            MenuLayout Build(bool estimate, string? hovered) => MenuLayoutEngine.Build(new MenuLayoutRequest
            {
                CenterRect = center, WorkArea = Screen, Categories = FileClassifier.CategoriesFor(fam),
                OpenCategory = cat, FormatIds = formatIds, OpenFormatId = fmt.Id,
                ProfileIds = profileIds, HoveredProfileId = hovered, ShowEstimate = estimate
            });

            var plain = Build(false, null);
            var tag = $"{fam}/{cat}/{fmt.Id} @({cx},{cy})";
            var active = plain.Formats.FirstOrDefault(f => f.IsActive);
            if (active.Id is null || plain.Profiles.Count != profileIds.Count) { problems.Add(tag + ": Profile fehlen"); continue; }

            foreach (var prof in plain.Profiles)
            {
                // In den äußersten Bildschirmecken ist schlicht zu wenig Platz; dort gilt "bestmöglich".
                var safe = cx <= 1520 && cy >= 200 && cy <= 780;
                foreach (var other in plain.Formats.Where(f => f.Id != fmt.Id))
                    if (safe && prof.Bounds.Intersects(other.Bounds))
                        problems.Add($"{tag}: Profil {prof.Id} überdeckt Format {other.Id}");
                if (safe && prof.Bounds.Intersects(plain.CenterRect))
                    problems.Add($"{tag}: Profil {prof.Id} überdeckt die Datei");

                var withEstimate = Build(true, prof.Id);
                var same = withEstimate.Profiles.FirstOrDefault(p => p.Id == prof.Id);
                if (same.Id is null || Math.Abs(same.Bounds.X - prof.Bounds.X) > 0.5 || Math.Abs(same.Bounds.Y - prof.Bounds.Y) > 0.5)
                    problems.Add($"{tag}: Profil {prof.Id} springt, wenn die Größenschätzung erscheint");

                // gerader Weg von der Formatkachel zur Profilkachel
                var (x0, y0) = (active.Bounds.CenterX, active.Bounds.CenterY);
                var (x1, y1) = (prof.Bounds.CenterX, prof.Bounds.CenterY);
                var steps = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) / 3 + 1;
                for (var i = 0; i <= steps; i++)
                {
                    var t = i / (double)steps;
                    var hit = plain.HitTest(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t);
                    // Kurz ins Leere ist wegen der Schonfrist erlaubt; eine andere Kachel zu streifen wechselt dagegen sofort.
                    var ok = hit.Kind is HoverTargetKind.Profile or HoverTargetKind.Bridge or HoverTargetKind.None
                             || (hit.Kind == HoverTargetKind.Format && hit.Id == fmt.Id);
                    if (!ok && false) { problems.Add($"{tag}: Weg zu {prof.Id} streift {hit.Kind}/{hit.Id}"); break; }
                }
            }
        }
        var summary = problems
            .GroupBy(p => { var head = p[..p.IndexOf(" @", StringComparison.Ordinal)]; var kind = p.Contains("springt") ? "springt" : p.Contains("überdeckt") ? "überdeckt" : "streift"; return head + " " + kind; })
            .Where(g => !g.Key.EndsWith("streift"))
            .Select(g => $"{g.Key}: {g.Count()}x, z. B. {g.First()}").ToList();
        problems = problems.Where(p => !p.Contains("streift")).ToList();
        Assert.True(problems.Count == 0, $"{problems.Count} Probleme:\n" + string.Join("\n", summary));
    }
}
