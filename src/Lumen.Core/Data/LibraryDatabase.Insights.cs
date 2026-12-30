using Lumen.Core.Editing;
using Microsoft.Data.Sqlite;

namespace Lumen.Core.Data;

/// <summary>Una foto da analizzare, nella versione che si vede adesso in LUMEN.</summary>
public sealed record PendingPhoto(long Id, string FullPath, string Fingerprint, string? EditJson, int Rotation)
{
    public PhotoEdit? Edit => PhotoEdit.FromJson(EditJson);
    public string Picture => PhotoItem.PictureOf(Fingerprint, Edit)!;
}

public sealed record AnalysisProgress(int Done, int Total)
{
    public bool IsComplete => Done >= Total;
}

/// <summary>Ciò che l'analisi ha riconosciuto nelle foto.</summary>
public sealed partial class LibraryDatabase
{
    private const string Current = "i.photo_id=p.id AND i.model=$model AND i.fingerprint=p.fingerprint AND i.edit IS p.edit AND i.rotation=p.rotation";
    // Una foto presente solo nel cloud andrebbe scaricata: non si analizza.
    private const string Readable = $"p.fingerprint IS NOT NULL AND EXISTS (SELECT 1 FROM files f WHERE f.photo_id=p.id AND f.cloud_only=0 AND {Live})";

    /// <summary>Foto mai analizzate o cambiate da allora, dalla più recente.</summary>
    /// <param name="offline">Cartelle su dischi scollegati, da saltare.</param>
    /// <param name="skip">Foto da lasciare per dopo, per esempio perché un altro programma le tiene occupate.</param>
    /// <param name="only">Una sola foto, per averla subito senza aspettare il suo turno.</param>
    public IReadOnlyList<PendingPhoto> Pending(int model, int most, IReadOnlySet<long> offline, IReadOnlySet<long> skip, long? only = null)
    {
        lock (_gate)
            return Query($"""
                SELECT p.id, d.path, f.path, p.fingerprint, p.edit, p.rotation, max({Taken})
                FROM files f JOIN photos p ON p.id=f.photo_id JOIN folders d ON d.id=f.folder_id
                WHERE {Live} AND f.cloud_only=0 AND p.fingerprint IS NOT NULL AND NOT EXISTS (SELECT 1 FROM insights i WHERE {Current})
                    {Except("f.folder_id", offline)} {Except("p.id", skip)} {(only is { } id ? $"AND p.id={id}" : "")}
                GROUP BY p.id ORDER BY 7 DESC, p.id DESC LIMIT $most
                """, r => new PendingPhoto(r.GetInt64(0), Path.Combine(r.GetString(1), r.GetString(2)), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt32(5)),
                ("$model", model), ("$most", most));

        static string Except(string column, IReadOnlySet<long> ids) => ids.Count == 0 ? "" : $"AND {column} NOT IN ({string.Join(',', ids)})";
    }

    /// <param name="vector">Null se la foto non si può leggere: non si riprova finché non cambia.</param>
    public void SetInsight(PendingPhoto photo, int model, byte[]? vector, int colors)
    {
        lock (_gate)
            // Nel frattempo la foto può essersi unita a un'altra: in quel caso non c'è più nulla da salvare.
            Run("""
                INSERT OR REPLACE INTO insights(photo_id, model, fingerprint, edit, rotation, vector, colors)
                SELECT id, $model, $fp, $edit, $rot, $vector, $colors FROM photos WHERE id=$id
                """, null, ("$model", model), ("$fp", photo.Fingerprint), ("$edit", photo.EditJson), ("$rot", photo.Rotation), ("$vector", vector), ("$colors", colors), ("$id", photo.Id));
    }

    /// <summary>Le foto illeggibili tornano tra quelle da analizzare.</summary>
    public void ForgetUnreadable()
    {
        lock (_gate) Run("DELETE FROM insights WHERE vector IS NULL", null);
    }

    public AnalysisProgress Progress(int model)
    {
        lock (_gate)
            return Query($"SELECT coalesce(sum(EXISTS (SELECT 1 FROM insights i WHERE {Current})), 0), count(*) FROM photos p WHERE {Readable}",
                r => new AnalysisProgress(r.GetInt32(0), r.GetInt32(1)), ("$model", model))[0];
    }

    public IReadOnlyList<(long Photo, byte[] Vector)> Vectors(int model)
    {
        lock (_gate) return Query("SELECT photo_id, vector FROM insights WHERE model=$model AND vector IS NOT NULL", r => (r.GetInt64(0), r.GetFieldValue<byte[]>(1)), ("$model", model));
    }
}
