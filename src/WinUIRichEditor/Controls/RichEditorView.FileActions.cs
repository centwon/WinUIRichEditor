using System;
using Microsoft.UI.Xaml;

namespace WinUIRichEditor.Controls;

// The Export / Import / Print file actions now live in RichEditorToolbar (so a standalone toolbar has them
// too). RichEditorView keeps the same public surface by forwarding straight to its embedded toolbar.
public partial class RichEditorView
{
    /// <summary>HWND of the owning window, required to show the file picker in an unpackaged app. Set this
    /// from the host (<c>WinRT.Interop.WindowNative.GetWindowHandle(window)</c>); Export/Import are inert
    /// until it is set, and Print needs it where nothing handles <see cref="PrintRequested"/>.
    /// Forwards to <see cref="RichEditorToolbar.WindowHandle"/>.</summary>
    public nint WindowHandle
    {
        get => Toolbar.WindowHandle;
        set => Toolbar.WindowHandle = value;
    }

    /// <summary>Whether the built-in Export/Import buttons are shown in the toolbar. Default true. Print has a switch of its
    /// own, <see cref="ShowPrintAction"/>. Forwards to <see cref="RichEditorToolbar.ShowFileActions"/>.</summary>
    public bool ShowFileActions
    {
        get => (bool)GetValue(ShowFileActionsProperty);
        set => SetValue(ShowFileActionsProperty, value);
    }

    /// <summary>Identifies the <see cref="ShowFileActions"/> dependency property.</summary>
    // Bindable on the view as upstream's is; the value is pushed to the toolbar. (Setting Toolbar.ShowFileActions
    // directly still works and is not reflected back here.)
    public static readonly DependencyProperty ShowFileActionsProperty = DependencyProperty.Register(
        nameof(ShowFileActions), typeof(bool), typeof(RichEditorView),
        new PropertyMetadata(true, (d, e) => ((RichEditorView)d).Toolbar.ShowFileActions = (bool)e.NewValue));

    /// <summary>Whether the built-in Print button is shown in the toolbar, and Ctrl+P in the editor prints. Default true.
    /// Either needs a handler of <see cref="PrintRequested"/> or a <see cref="WindowHandle"/>.
    /// Forwards to <see cref="RichEditorToolbar.ShowPrintAction"/>.</summary>
    public bool ShowPrintAction
    {
        get => (bool)GetValue(ShowPrintActionProperty);
        set => SetValue(ShowPrintActionProperty, value);
    }

    /// <summary>Identifies the <see cref="ShowPrintAction"/> dependency property.</summary>
    public static readonly DependencyProperty ShowPrintActionProperty = DependencyProperty.Register(
        nameof(ShowPrintAction), typeof(bool), typeof(RichEditorView),
        new PropertyMetadata(true, (d, e) => ((RichEditorView)d).Toolbar.ShowPrintAction = (bool)e.NewValue));

    /// <summary>Raised by the built-in Print button and by Ctrl+P in the editor. A host handles this to drive its own
    /// print or preview. Without a handler the two show the Windows print dialog once <see cref="WindowHandle"/> is set.
    /// Forwards to <see cref="RichEditorToolbar.PrintRequested"/>.</summary>
    public event EventHandler? PrintRequested
    {
        add => Toolbar.PrintRequested += value;
        remove => Toolbar.PrintRequested -= value;
    }
}
