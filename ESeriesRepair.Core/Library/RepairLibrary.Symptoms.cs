namespace ESeriesRepair.Core.Library;

/// <summary>What the customer notices ("oil leak"), or a part of the car it is noticed at.</summary>
/// <param name="Parent">0: it is at the top.</param>
/// <param name="Name">English.</param>
public sealed record Symptom(int Id, int Parent, string Name);

public sealed partial class RepairLibrary
{
    /// <summary>A library that was made before the app knew symptoms has the TIS, but not these.</summary>
    public bool HasSymptoms => Query("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'symptom'", r => r.GetInt32(0)).Single() > 0;

    /// <summary>The tree of symptoms from the old TIS, in its order.</summary>
    public IReadOnlyList<Symptom> Symptoms => HasSymptoms ? Query("SELECT id, parent, name FROM symptom ORDER BY id", r => new Symptom(r.GetInt32(0), r.GetInt32(1), r.GetString(2))) : [];

    /// <summary>What to read, by the number of the symptom: each document only at the most exact ones.</summary>
    public ILookup<int, Document> SymptomDocuments() => (HasSymptoms
        ? Query($"SELECT {DocumentColumns}, s.symptom FROM {DocumentTables} JOIN symptom_document s ON s.document = d.id ORDER BY d.id", r => (Symptom: r.GetInt32(10), Document: ReadDocument(r))) : [])
        .ToLookup(s => s.Symptom, s => s.Document);
}
