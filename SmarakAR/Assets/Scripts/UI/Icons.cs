namespace Smarak.AR
{
    /// <summary>
    /// Material Symbols Rounded code points for UI Toolkit labels with the <c>.icon</c> class (same glyphs as
    /// HudBuilder.Ic, written as escapes so they stay readable). Private-use code points are set from C#, not UXML.
    /// The UI Toolkit builder fails if the font is missing any glyph in <see cref="All"/>.
    /// </summary>
    public static class Icons
    {
        public const string Home = "\ue9b2", Scan = "\uf206", Info = "\ue88e", Map = "\ue55b", Layers = "\ue53b",
            Touch = "\ue913", ViewAR = "\uefc9", Hand = "\ue925", Back = "\ue5cb", Close = "\ue5cd",
            Lock = "\ue899", LockOpen = "\ue898", Visible = "\ue8f4", Hidden = "\ue8f5", ExpandMore = "\ue5cf",
            Forward = "\ue5cc", Mosque = "\ueab2", Fort = "\ueaad", Train = "\ue570", Place = "\ue0c8",
            TripOrigin = "\ue57b", Schedule = "\ue8b5", Calendar = "\ue935", Event = "\ue878", Sunny = "\ue430",
            Group = "\ue7ef", ArrowForward = "\ue5c8", Star = "\ue838", Car = "\ue531", ArrowBack = "\ue5c4";

        public static readonly string[] All = { Home, Scan, Info, Map, Layers, Touch, ViewAR, Hand, Back, Close,
            Lock, LockOpen, Visible, Hidden, ExpandMore, Forward, Mosque, Fort, Train, Place, TripOrigin, Schedule, Calendar,
            Event, Sunny, Group, ArrowForward, Star, Car, ArrowBack };
    }
}
