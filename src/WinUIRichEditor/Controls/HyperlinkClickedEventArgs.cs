using System;

namespace WinUIRichEditor.Controls;

/// <summary>Event data for <see cref="RichEditor.HyperlinkClicked"/>.</summary>
public sealed class HyperlinkClickedEventArgs : EventArgs
{
    /// <summary>Creates event data for the clicked link address.</summary>
    public HyperlinkClickedEventArgs(string uri) => Uri = uri ?? throw new ArgumentNullException(nameof(uri));

    /// <summary>The link address (<see cref="Documents.Run.NavigateUri"/>) that was activated.</summary>
    public string Uri { get; }

    /// <summary>Set to <see langword="true"/> to stop the editor from opening the address with the system shell.</summary>
    public bool Handled { get; set; }
}
