namespace Lumen.Core.Data;

public readonly record struct PhotoPlace(long FolderId, string Directory, long PhotoId);

/// <param name="SubPath">Vuoto per la cartella aggiunta alla libreria.</param>
/// <param name="Count">Foto diverse nella cartella e in quelle al suo interno.</param>
public sealed record FolderNode(long FolderId, string SubPath, string Name, int Count, IReadOnlyList<FolderNode> Children);

/// <summary>Le cartelle della libreria con le sottocartelle che contengono foto, in ordine alfabetico.</summary>
public static class FolderTree
{
    public static IReadOnlyList<FolderNode> Build(IReadOnlyList<LibraryFolder> folders, IEnumerable<PhotoPlace> places)
    {
        var known = places.ToLookup(p => p.FolderId);
        return [.. folders.Select(f =>
        {
            var root = new Draft(Path.GetFileName(f.Path) is { Length: > 0 } name ? name : f.Path, "");
            foreach (var directory in known[f.Id].GroupBy(p => p.Directory))
            {
                var at = root;
                at.Photos.UnionWith(directory.Select(p => p.PhotoId));
                foreach (var part in directory.Key.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!at.Children.TryGetValue(part, out var next)) at.Children[part] = next = new Draft(part, Path.Combine(at.SubPath, part));
                    at = next;
                    at.Photos.UnionWith(directory.Select(p => p.PhotoId));
                }
            }
            return root.Finish(f.Id);
        })];
    }

    private sealed class Draft(string name, string subPath)
    {
        public string SubPath => subPath;
        public HashSet<long> Photos { get; } = [];
        public SortedDictionary<string, Draft> Children { get; } = new(StringComparer.CurrentCultureIgnoreCase);
        public FolderNode Finish(long folder) => new(folder, subPath, name, Photos.Count, [.. Children.Values.Select(c => c.Finish(folder))]);
    }
}
