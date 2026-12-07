using Ghostty.Native;
using Microsoft.UI.Input;

namespace Ghostty.Controls;

/// <summary>Maps libghostty mouse shapes to Windows system cursors.</summary>
internal static class Cursors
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

    /// <summary>mouse-hide-while-typing. Not supported yet (see #26).</summary>
    public static void SetHidden(bool hidden) { }
}
