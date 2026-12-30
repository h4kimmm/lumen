namespace Lumen.Core.Data;

/// <param name="SubPath">Vuoto per la cartella aggiunta alla libreria.</param>
public sealed record FolderNode(long FolderId, string SubPath, string Name, IReadOnlyList<FolderNode> Children);

/// <summary>Le cartelle della libreria con le sottocartelle che contengono foto, in ordine alfabetico.</summary>
public static class FolderTree
{
    public static IReadOnlyList<FolderNode> Build(IReadOnlyList<LibraryFolder> folders, IEnumerable<(long FolderId, string Directory)> directories)
    {
        var known = directories.ToLookup(d => d.FolderId, d => d.Directory);
        return [.. folders.Select(f =>
        {
            var root = new Draft(Path.GetFileName(f.Path) is { Length: > 0 } name ? name : f.Path, "");
            foreach (var directory in known[f.Id])
            {
                var at = root;
                foreach (var part in directory.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!at.Children.TryGetValue(part, out var next)) at.Children[part] = next = new Draft(part, Path.Combine(at.SubPath, part));
                    at = next;
                }
            }
            return root.Finish(f.Id);
        })];
    }

    private sealed class Draft(string name, string subPath)
    {
        public string SubPath => subPath;
        public SortedDictionary<string, Draft> Children { get; } = new(StringComparer.CurrentCultureIgnoreCase);
        public FolderNode Finish(long folder) => new(folder, subPath, name, [.. Children.Values.Select(c => c.Finish(folder))]);
    }
}
