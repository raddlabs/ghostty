using System.Runtime.InteropServices;
using Ghostty.Native;
using Microsoft.UI.Input;

namespace Ghostty.Controls;

/// <summary>Maps libghostty mouse shapes to Windows system cursors.</summary>
internal static partial class Cursors
{
    static readonly Dictionary<InputSystemCursorShape, InputCursor> Cache = [];

    static InputCursor Get(InputSystemCursorShape shape)
    {
        if (!Cache.TryGetValue(shape, out var c))
        {
            c = InputSystemCursor.Create(shape);
            Cache[shape] = c;
        }
        return c;
    }

    public static InputCursor For(MouseShape shape) => Get(shape switch
    {
        MouseShape.Text or MouseShape.VerticalText => InputSystemCursorShape.IBeam,
        MouseShape.Pointer => InputSystemCursorShape.Hand,
        MouseShape.Help => InputSystemCursorShape.Help,
        MouseShape.Progress => InputSystemCursorShape.AppStarting,
        MouseShape.Wait => InputSystemCursorShape.Wait,
        MouseShape.Cell or MouseShape.Crosshair => InputSystemCursorShape.Cross,
        MouseShape.Move or MouseShape.AllScroll or MouseShape.Grab or MouseShape.Grabbing => InputSystemCursorShape.SizeAll,
        MouseShape.NoDrop or MouseShape.NotAllowed => InputSystemCursorShape.UniversalNo,
        MouseShape.ColResize or MouseShape.EResize or MouseShape.WResize or MouseShape.EwResize => InputSystemCursorShape.SizeWestEast,
        MouseShape.RowResize or MouseShape.NResize or MouseShape.SResize or MouseShape.NsResize => InputSystemCursorShape.SizeNorthSouth,
        MouseShape.NeResize or MouseShape.SwResize or MouseShape.NeswResize => InputSystemCursorShape.SizeNortheastSouthwest,
        MouseShape.NwResize or MouseShape.SeResize or MouseShape.NwseResize => InputSystemCursorShape.SizeNorthwestSoutheast,
        _ => InputSystemCursorShape.Arrow,
    });

    [LibraryImport("user32.dll")]
    private static partial int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool show);

    /// <summary>Is the pointer hidden (mouse-hide-while-typing)?</summary>
    public static bool Hidden { get; private set; }

    /// <summary>
    /// mouse-hide-while-typing: libghostty hides the pointer on typing and
    /// shows it again when the mouse moves. ShowCursor keeps a display
    /// counter, so only change it on a real transition to stay balanced.
    /// UI thread only (the counter belongs to the calling thread).
    /// </summary>
    public static void SetHidden(bool hidden)
    {
        if (Hidden == hidden) return;
        Hidden = hidden;
        ShowCursor(!hidden);
    }
}
