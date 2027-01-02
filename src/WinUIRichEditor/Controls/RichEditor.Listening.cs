using System;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Text.Core;

namespace WinUIRichEditor.Controls;

// What the editor hears from the objects that would otherwise never let go of it.
//
// The editor holds these objects, and a handler of its own on one of them makes it hold the editor: a circle through native
// code. The collector can see such a circle among XAML's own elements and take it away, but not here. The Win2D canvas and
// the panel that holds it, the text input context (and a DispatcherQueueTimer, which the editor no longer has) are not
// wholly part of what it is told, so ONE handler on any of them kept the editor, its document and its pictures for as long
// as the process ran: 10 of 10 editors opened and closed were still there (measured 2027-01-02; a 300-paragraph document
// opened and closed 120 times grew the process by 96 MB and went on growing, now by 20 MB in the first 60 and no more).
//
// So these handlers hold the editor weakly. That needs nothing done on Unloaded and undone on Loaded, which a tab or a
// cached page raises again and again. An editor in use is held by its parent, as every control is, not by these.
//
// Everything here is STATIC so that no lambda can hold the editor by way of `this`. An event of one of these objects is
// listened to here and nowhere else. A DispatcherTimer (stopped), the ScrollViewer and the editor's own events are safe as they are.
public partial class RichEditor
{
    private static RichEditor? Of(WeakReference<RichEditor> me) => me.TryGetTarget(out var editor) ? editor : null;

    private static void ListenTo(CanvasVirtualControl canvas, Grid surface, WeakReference<RichEditor> me)
    {
        canvas.RegionsInvalidated += (s, e) => Of(me)?.OnRegionsInvalidated(s, e);
        canvas.CreateResources += (_, e) => Of(me)?.OnCreateResources(e.Reason);
        canvas.KeyDown += (s, e) => Of(me)?.OnEditorKeyDown(s, e);
        canvas.KeyUp += (s, e) => Of(me)?.OnEditorKeyUp(s, e); // Ctrl let go mid-drag (RichEditor.DragBlock.cs)
        canvas.CharacterReceived += (s, e) => Of(me)?.OnEditorCharacterReceived(s, e);
        canvas.GotFocus += (_, _) => Of(me)?.OnCanvasGotFocus();
        canvas.LostFocus += (_, _) => Of(me)?.OnCanvasLostFocus();

        surface.PointerPressed += (s, e) => Of(me)?.OnCanvasPointerPressed(s, e);
        surface.PointerMoved += (s, e) => Of(me)?.OnCanvasPointerMoved(s, e);
        surface.PointerReleased += (s, e) => Of(me)?.OnCanvasPointerReleased(s, e);
        surface.PointerCaptureLost += (s, e) => Of(me)?.OnCanvasPointerCaptureLost(s, e);
        surface.PointerWheelChanged += (s, e) => Of(me)?.OnCanvasPointerWheel(s, e);
        surface.RightTapped += (s, e) => Of(me)?.OnCanvasRightTapped(s, e); // RichEditor.ContextMenu.cs
    }

    private static void ListenTo(CoreTextEditContext context, WeakReference<RichEditor> me)
    {
        context.TextRequested += (s, e) => Of(me)?.OnImeTextRequested(s, e);
        context.SelectionRequested += (s, e) => Of(me)?.OnImeSelectionRequested(s, e);
        context.TextUpdating += (s, e) => Of(me)?.OnImeTextUpdating(s, e);
        context.SelectionUpdating += (s, e) => Of(me)?.OnImeSelectionUpdating(s, e);
        context.FormatUpdating += (s, e) => Of(me)?.OnImeFormatUpdating(s, e);
        context.LayoutRequested += (s, e) => Of(me)?.OnImeLayoutRequested(s, e);
        context.CompositionStarted += (_, _) => Of(me)?.BeginComposition();
        context.CompositionCompleted += (_, _) => Of(me)?.EndComposition();
        context.FocusRemoved += (_, _) => Of(me)?.OnImeFocusRemoved();
    }
}
