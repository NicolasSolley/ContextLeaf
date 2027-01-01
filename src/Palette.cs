using System.Windows.Data;
using System.Windows.Media;

namespace Notes;

// Text runs, styles and custom drawing layers retain their brushes. Binding the
// color prevents WPF from freezing those brushes when it seals a shared style.
// Switching themes leaves the editor, selection and undo history intact.
public static class Palette
{
    private static readonly List<Action<bool>> switches = [];
    private static bool light;

    private static SolidColorBrush Pair(string darkHex, string lightHex)
    {
        var dark = (Color)ColorConverter.ConvertFromString(darkHex);
        var day = (Color)ColorConverter.ConvertFromString(lightHex);
        var color = new SolidColorBrush(dark);
        var result = new SolidColorBrush(dark);
        BindingOperations.SetBinding(result, SolidColorBrush.ColorProperty,
            new Binding(nameof(SolidColorBrush.Color)) { Source = color, Mode = BindingMode.OneWay });
        switches.Add(useLight => color.Color = useLight ? day : dark);
        return result;
    }

    internal static void Apply(bool useLight)
    {
        if (light == useLight) return;
        light = useLight;
        foreach (var update in switches) update(useLight);
    }

    public static SolidColorBrush Ink { get; } = Pair("#CBD4E6", "#263648");
    public static SolidColorBrush Muted { get; } = Pair("#9DAAC0", "#58697E");
    public static SolidColorBrush Accent { get; } = Pair("#A4CBFF", "#175FAA");
    public static SolidColorBrush FileChanged { get; } = Pair("#7BDCC0", "#087558");
    public static SolidColorBrush Active { get; } = Pair("#334667", "#D4E6FF");
    public static SolidColorBrush SelectedInk { get; } = Pair("#E3EDFF", "#123D70");
    public static SolidColorBrush TitleInk { get; } = Pair("#E0E7F2", "#15233A");
    public static SolidColorBrush DimIcon { get; } = Pair("#A0ADC2", "#586D85");
    public static SolidColorBrush FolderOptions { get; } = Pair("#8290A8", "#5E718A");
    public static SolidColorBrush SearchMatch { get; } = Pair("#405C81", "#FFECB3");
    public static SolidColorBrush PaneHeader { get; } = Pair("#202531", "#EFF3F8");
    public static SolidColorBrush EmptyPane { get; } = Pair("#1B1F29", "#F8FAFD");
    public static SolidColorBrush SidebarRule { get; } = Pair("#383F4F", "#D3DBE5");
    public static SolidColorBrush SidebarHeading { get; } = Pair("#94A3B9", "#51647C");
    public static SolidColorBrush Unselected { get; } = Pair("#B4BDCD", "#384B63");
    public static SolidColorBrush ActionText { get; } = Pair("#D9DFEF", "#293E56");
    public static SolidColorBrush ActionHover { get; } = Pair("#313949", "#E1E9F4");
    public static SolidColorBrush ActionPressed { get; } = Pair("#293344", "#D1DFF1");
    public static SolidColorBrush Focus { get; } = Pair("#99BFF0", "#3675BA");
    public static SolidColorBrush Disabled { get; } = Pair("#67748C", "#798699");
    public static SolidColorBrush ModeBase { get; } = Pair("#252525", "#E5EAF1");
    public static SolidColorBrush ModeHover { get; } = Pair("#393939", "#D6E0EF");
    public static SolidColorBrush ModeSelected { get; } = Pair("#515151", "#C3D5EC");
    public static SolidColorBrush ModeInk { get; } = Pair("#EFEFEF", "#1E3652");
    public static SolidColorBrush Caret { get; } = Pair("#96C4FF", "#135FA7");
    public static SolidColorBrush Selection { get; } = Pair("#608CCE", "#96C5FF");
    public static SolidColorBrush TaskEdge { get; } = Pair("#737B86", "#8997A9");
    public static SolidColorBrush TaskBox { get; } = Pair("#32363D", "#F8FAFD");
    public static SolidColorBrush TaskHover { get; } = Pair("#B4D8FF", "#285D9F");
    public static SolidColorBrush Checked { get; } = Pair("#658FCC", "#346FBE");
    public static SolidColorBrush CheckedHover { get; } = Pair("#79A2DF", "#22569B");
    public static SolidColorBrush Menu { get; } = Pair("#252C3A", "#FFFFFF");
    public static SolidColorBrush MenuBorder { get; } = Pair("#43516B", "#C5D0DF");
    public static SolidColorBrush Shortcut { get; } = Pair("#9BA9C0", "#586C82");
    public static SolidColorBrush MenuHover { get; } = Pair("#374258", "#E6EFFB");
    public static SolidColorBrush MarkerPress { get; } = Pair("#CAFFEF", "#054432");
    public static SolidColorBrush Scroll { get; } = Pair("#465064", "#A6B3C5");
    public static SolidColorBrush ScrollHover { get; } = Pair("#77869D", "#6B7E96");
    public static SolidColorBrush Card { get; } = Pair("#222834", "#FFFFFF");
    public static SolidColorBrush CardHover { get; } = Pair("#2A3241", "#F1F6FE");
    public static SolidColorBrush CardOutline { get; } = Pair("#536782", "#88A6CB");
    public static SolidColorBrush CardPress { get; } = Pair("#303D52", "#E7F0FD");
    public static SolidColorBrush TextField { get; } = Pair("#191F2A", "#FFFFFF");
    public static SolidColorBrush Status { get; } = Pair("#2B3547", "#E2EDFB");
    public static SolidColorBrush Error { get; } = Pair("#FFB6B2", "#B12625");
    public static SolidColorBrush StatusInk { get; } = Pair("#DEECFF", "#15345B");
    public static SolidColorBrush Divider { get; } = Pair("#384152", "#C8D4E0");
    public static SolidColorBrush Paper { get; } = Pair("#191B20", "#FFFFFF");
    public static SolidColorBrush Prose { get; } = Pair("#EBEDF1", "#202B38");
    public static SolidColorBrush Heading { get; } = Pair("#F6F7FA", "#111D2D");
    public static SolidColorBrush Hint { get; } = Pair("#858B97", "#647489");
    public static SolidColorBrush Source { get; } = Pair("#EDF0F6", "#233448");
    public static SolidColorBrush Picture { get; } = Pair("#14171D", "#E8EEF6");
    public static SolidColorBrush PeerLabel { get; } = Pair("#122921", "#FFFFFF");
    public static SolidColorBrush Alert { get; } = Pair("#FFCF95", "#8C4C00");
    public static SolidColorBrush InlineCode { get; } = Pair("#2F333B", "#E9EEF5");
    public static SolidColorBrush Link { get; } = Pair("#72B9FF", "#005FB5");
    public static SolidColorBrush EditBadge { get; } = Pair("#223836", "#D6F2E7");
    public static SolidColorBrush EditInk { get; } = Pair("#A0E3D1", "#095843");
    public static SolidColorBrush EditTint { get; } = Pair("#297BDCC0", "#300FA776");
    public static SolidColorBrush LineNumber { get; } = Pair("#6E7E97", "#657791");
    public static SolidColorBrush LineFocus { get; } = Pair("#99C2F9", "#124E97");
    public static SolidColorBrush LineEdge { get; } = Pair("#333C4D", "#D6DFED");
    public static SolidColorBrush SyntaxBlue { get; } = Pair("#57B2FF", "#0755A6");
    public static SolidColorBrush SyntaxGreen { get; } = Pair("#A8E65F", "#427313");
    public static SolidColorBrush SyntaxPink { get; } = Pair("#ED94D3", "#A52981");
    public static SolidColorBrush SyntaxCyan { get; } = Pair("#59DEF0", "#006E80");
    public static SolidColorBrush SyntaxGold { get; } = Pair("#FFC980", "#964800");
    public static SolidColorBrush SyntaxMuted { get; } = Pair("#99ACC0", "#52667E");
    public static SolidColorBrush SyntaxPurple { get; } = Pair("#C0A3FE", "#6C39B5");
    public static SolidColorBrush CardBlue { get; } = Pair("#9DC6FF", "#2366AA");
    public static SolidColorBrush CardMint { get; } = Pair("#80DBC1", "#08755E");
    public static SolidColorBrush CardGold { get; } = Pair("#F0C17D", "#955911");
    public static SolidColorBrush CardLilac { get; } = Pair("#C3AEFF", "#704CAD");
}
