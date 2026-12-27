namespace Mediarium.Services;

/// <summary>What differs between builds of the app that share this code: the name (also of the data folder) and how faces are compared.
/// The limits belong to the prints <see cref="FacePrinter"/> makes; another model needs other ones.</summary>
public static class Edition
{
    public const string Name = "Mediarium";
    public const string Home = " · github.com/borasavkar/mediarium";

    /// <summary>How many numbers a face print has. Prints of another size come from another model and can't be compared.</summary>
    public const int PrintSize = 128;

    /// <summary>See <see cref="FaceMatcher"/>.</summary>
    public const double Ask = 0.40, Auto = 0.46, AutoMargin = 0.08, Not = 0.30, Rejected = 0.45,
        SameGroup = 0.40, SameMiddle = 0.52, SameIgnored = 0.60, SameIgnoredPair = 0.55, IgnoredMargin = 0.05;

    /// <summary>Called once at the start, before the library is opened.</summary>
    public static void Prepare(string dataDir) { }
}
