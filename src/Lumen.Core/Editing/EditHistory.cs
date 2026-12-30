namespace Lumen.Core.Editing;

/// <param name="Rotation">Gradi in senso orario, a quarti di giro.</param>
public readonly record struct EditState(PhotoEdit Edit, int Rotation);

/// <summary>I passi di un ritocco. Più movimenti di fila dello stesso comando contano come uno.</summary>
public sealed class EditHistory(EditState start)
{
    private readonly List<EditState> _past = [], _future = [];
    private string? _last;

    public EditState Start { get; private set; } = start;
    public EditState Now { get; private set; } = start;
    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public bool IsChanged => Now.Rotation != Start.Rotation || Now.Edit.Clean() != Start.Edit.Clean();

    /// <param name="what">Il comando usato, o null se ogni uso è un passo a sé.</param>
    public void Set(EditState state, string? what = null)
    {
        if (state == Now) return;
        if (what is null || what != _last) _past.Add(Now);
        // Tornati al punto di partenza con lo stesso cursore, non c'è nulla da annullare.
        else if (_past.Count > 0 && _past[^1] == state) { _past.RemoveAt(_past.Count - 1); what = null; }
        _future.Clear();
        (Now, _last) = (state, what);
    }

    /// <summary>Il movimento è finito: il prossimo conta come un passo nuovo.</summary>
    public void Pause() => _last = null;

    public void Undo() => Move(_past, _future);
    public void Redo() => Move(_future, _past);

    /// <summary>Salvato: da qui in poi non c'è nulla da perdere.</summary>
    public void MarkSaved() => Start = Now;

    private void Move(List<EditState> from, List<EditState> to)
    {
        if (from.Count == 0) return;
        to.Add(Now);
        Now = from[^1];
        from.RemoveAt(from.Count - 1);
        _last = null;
    }
}
