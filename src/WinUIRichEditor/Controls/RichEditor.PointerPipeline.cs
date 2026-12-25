using Windows.Foundation;
using Microsoft.UI.Xaml.Input;

namespace WinUIRichEditor.Controls;

// The pointer pipeline: the seam that lets a test drive a whole gesture in the ORDER the framework
// produces it (press → capture → move → release → capture-lost), instead of calling the pieces.
//
// WHY THIS EXISTS. The pointer handlers used to take `PointerRoutedEventArgs` all the way down, and that
// type cannot be constructed — neither can `Pointer`. So the control exposed "the handler minus its
// pointer capture" (TableDrawPressAt, BeginImageResizeAt, ArmObjectDragAt …) and the tests called those.
// What that leaves untested is the capture itself, and capture is where the defects were:
// `ReleasePointerCapture` raises `PointerCaptureLost` SYNCHRONOUSLY, so a release handler that lets go of
// the pointer before it finishes its work is cancelled by its own release. That shipped once — every table
// draw silently inserted nothing (2026-09-19, regression of the fix that added the capture-lost cancel),
// with a full green suite; a person found it. Three other handlers carry the same ordering rule in a
// comment (EndColumnResize, EndRowResize, EndObjectDrag) and nothing enforced any of them.
//
// THE RULE. Everything a pointer handler needs from the framework is exactly this: where the pointer is,
// which button, which modifiers, and the ability to take and release the capture. `PointerStep` carries
// those four, so every handler below the event boundary takes a `PointerStep` and the event handlers
// themselves shrink to adapters that build one. The adapters must stay adapters — logic that lives in
// them is logic no test can reach, which is the hole this file closes.
//
// MODIFIERS. `Ctrl`/`Shift` in the pointer path used to be static reads of the real keyboard
// (InputKeyboardSource), which no test can set. They are read ONCE per event, in the adapter, and travel
// on the step. The keyboard handlers still read them directly — they are driven by key events, not here.
public partial class RichEditor
{
    /// <summary>The pointer capture, as the handlers use it. The real implementation is the canvas;
    /// a test substitutes one that records the order and raises capture-lost the way WinUI does.</summary>
    internal interface IPointerCapture
    {
        void Capture();
        /// <summary>Releases the capture. Like WinUI, this raises capture-lost SYNCHRONOUSLY when the
        /// pointer was held — which is why every release handler finishes its work first.</summary>
        void Release();
    }

    /// <summary>One pointer event, reduced to what the handlers actually read from it:
    /// <c>ViewPos</c> is in canvas (physical) coordinates — the handlers call <c>ViewToDoc</c> themselves,
    /// so the zoom/page mapping stays inside the tested path; <c>RightButton</c> says that a button other than
    /// the left one made the event (<see cref="IsOtherButton"/>); <c>Ctrl</c> and
    /// <c>Shift</c> are the state at the moment of the event; <c>Capture</c> is the pointer capture.</summary>
    internal readonly record struct PointerStep(
        Point ViewPos,
        bool RightButton,
        bool Ctrl,
        bool Shift,
        IPointerCapture Capture,
        bool Alt = false,
        bool AppInactive = false);

    // The real capture: the canvas and the pointer that the event carried.
    private sealed class CanvasCapture(Microsoft.UI.Xaml.UIElement canvas, Pointer pointer) : IPointerCapture
    {
        public void Capture() => canvas.CapturePointer(pointer);
        public void Release() => canvas.ReleasePointerCapture(pointer);
    }

    // The one place `PointerRoutedEventArgs` is unpacked.
    private PointerStep StepFrom(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_canvas);
        return new PointerStep(p.Position, IsOtherButton(p.Properties.PointerUpdateKind), Ctrl, Shift,
                               new CanvasCapture(_canvas, e.Pointer), Alt,
                               AppInactive: PointerDragLive && !AppIsForeground());
    }

    // Whether the button that made this event is not the left one: the right one has its menu, and the middle and side
    // buttons placed the caret and opened links as the left one does. Touch and pen report Other.
    internal static bool IsOtherButton(Microsoft.UI.Input.PointerUpdateKind kind)
        => kind is not (Microsoft.UI.Input.PointerUpdateKind.Other or Microsoft.UI.Input.PointerUpdateKind.LeftButtonPressed
                        or Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased);

    // A drag, resize, drag-select or table draw that holds the pointer.
    private bool PointerDragLive => !_gesture.IsNone || _tableDrawStart != null;

    // WinUI keeps the pointer capture while the button is held even when another window takes the foreground,
    // so no capture-lost arrives and the drag went on until the release (live check, 2026-12-19). The step
    // says so instead, and a drag ends at the first pointer event that finds the app in the background
    // (EndDragsIfAppInactive). Read only while a drag is live: two calls per event, none on a plain hover.
    private static bool AppIsForeground()
    {
        var fg = GetForegroundWindow();
        if (fg == System.IntPtr.Zero) return false;
        GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)System.Environment.ProcessId;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern System.IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);

    /// <summary>Ends whatever drag is live when the step says the app is in the background, as a lost capture
    /// does upstream — a resize keeps the size it reached, a table draw or a drop is abandoned — and lets go of
    /// the pointer. Returns <see langword="true"/> when it ended one; the event is then spent.</summary>
    private bool EndDragsIfAppInactive(PointerStep s)
    {
        if (!s.AppInactive || !PointerDragLive) return false;
        EndPointerDrags();
        s.Capture.Release(); // raises capture-lost, which now finds nothing live
        return true;
    }
}
