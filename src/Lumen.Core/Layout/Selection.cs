using Lumen.Core.Data;

namespace Lumen.Core.Layout;

/// <summary>Le foto scelte nella griglia. Quella corrente è dove si trova la tastiera e da cui parte una selezione estesa.</summary>
public sealed class Selection
{
    private readonly HashSet<long> _ids = [];
    private long? _anchor;

    public long? Current { get; private set; }
    public int Count => _ids.Count;
    public bool Contains(long id) => _ids.Contains(id);

    public void Clear()
    {
        _ids.Clear();
        Current = _anchor = null;
    }

    public void Only(long id)
    {
        _ids.Clear();
        _ids.Add(id);
        Current = _anchor = id;
    }

    public void Toggle(long id)
    {
        if (!_ids.Remove(id)) { _ids.Add(id); Current = _anchor = id; }
        else if (_ids.Count == 0) Clear();
        else if (Current == id) Current = _anchor = _ids.First();
    }

    /// <summary>Tutte le foto tra il punto di partenza e questa. Il punto di partenza non cambia, così si può correggere.</summary>
    public void Extend(int index, IReadOnlyList<PhotoItem> photos)
    {
        var from = 0;
        while (from < photos.Count && photos[from].Id != _anchor) from++;
        if (from == photos.Count) { Only(photos[index].Id); return; }
        _ids.Clear();
        for (var i = Math.Min(from, index); i <= Math.Max(from, index); i++) _ids.Add(photos[i].Id);
        Current = photos[index].Id;
    }

    public void All(IReadOnlyList<PhotoItem> photos)
    {
        if (photos.Count == 0) return;
        foreach (var photo in photos) _ids.Add(photo.Id);
        Current ??= photos[0].Id;
        _anchor ??= Current;
    }

    /// <summary>Le foto uscite dalla griglia non restano scelte: un comando non deve toccare ciò che non si vede.</summary>
    public void Keep(IReadOnlyList<PhotoItem> photos)
    {
        if (_ids.Count == 0) return;
        _ids.IntersectWith(photos.Select(p => p.Id));
        if (_ids.Count == 0) Clear();
        else if (Current is { } current && !_ids.Contains(current)) Current = _anchor = _ids.First();
        else if (_anchor is { } anchor && !_ids.Contains(anchor)) _anchor = Current;
    }
}
