namespace ESeriesRepair.Core.Library;

/// <summary>What a document is about. The numbers are stored in the library.</summary>
public enum DocumentKind
{
    /// <summary>How to remove, replace, adjust something (REP).</summary>
    Repair = 1,
    /// <summary>General notes on repairs (REH).</summary>
    RepairNote = 2,
    /// <summary>Tightening torques (AZD).</summary>
    Torque = 3,
    /// <summary>Technical data (TED).</summary>
    TechnicalData = 4,
    /// <summary>Special tools (SWZ).</summary>
    SpecialTool = 5,
    /// <summary>Tools and equipment of the workshop (SWS).</summary>
    Workshop = 6,
    /// <summary>Service information (SIT).</summary>
    ServiceInformation = 7,
    /// <summary>How a system works, for training (FTD).</summary>
    Training = 8,
    /// <summary>Oils, greases, fluids (SBS).</summary>
    OperatingFluid = 9,
    /// <summary>Torques, data or fluids of a whole group on one page (COM).</summary>
    Overview = 10,
    /// <summary>What to check at an inspection or an oil service, as a list to tick off (ISB). Only the old TIS has it.</summary>
    Inspection = 11,
}

public static class DocumentKinds
{
    /// <summary>The kinds by the name they have in ISTA.</summary>
    public static readonly IReadOnlyDictionary<string, DocumentKind> OfIsta = new Dictionary<string, DocumentKind>
    {
        ["REP"] = DocumentKind.Repair,
        ["REH"] = DocumentKind.RepairNote,
        ["AZD"] = DocumentKind.Torque,
        ["TED"] = DocumentKind.TechnicalData,
        ["SWZ"] = DocumentKind.SpecialTool,
        ["SWS"] = DocumentKind.Workshop,
        ["SIT"] = DocumentKind.ServiceInformation,
        ["FTD"] = DocumentKind.Training,
        ["SBS"] = DocumentKind.OperatingFluid,
        ["COM"] = DocumentKind.Overview,
    };
}

/// <summary>A document, without its content.</summary>
/// <param name="Key">What ISTA calls it ("REP-REP-RAE4634-3411000").</param>
/// <param name="Number">The number of the job or tool ("3411000"), or "" for those that have none.</param>
/// <param name="Title">English.</param>
/// <param name="Date">Of the last change, "2019-08-09".</param>
/// <param name="Fit">For <see cref="RepairLibrary.FitOf"/>; 0: for every car.</param>
/// <param name="Group">"3411", "34", or "" when it belongs to none.</param>
/// <param name="Variant">What tells it from others with the same title ("E46 SEDAN"), or "".</param>
public sealed record Document(int Id, string Key, DocumentKind Kind, string Number, string Title, string Date, int Fit, string Group = "", string Variant = "", DocumentSource Source = DocumentSource.Ista);

public enum DocumentSource
{
    Ista = LibraryFormat.Ista,
    /// <summary>From the disc of the old TIS, since ISTA does not have it.</summary>
    Tis = LibraryFormat.Tis,
    /// <summary>Scanned pages of an old book.</summary>
    Book = LibraryFormat.Books,
}

/// <param name="Link">As in the attribute LINKID of the page.</param>
/// <param name="Film">".mp4" or ".wmv"; "" for a picture.</param>
public sealed record DocumentPicture(string Link, int Id, string Film);
