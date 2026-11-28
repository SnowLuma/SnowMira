namespace SnowMira;

// Startup and activation errors must also be readable when WebView2 cannot start.
internal static class NoticeWindow
{
    public static void Display(string message, IWin32Window? owner = null)
    {
        var page = new TaskDialogPage
        {
            Caption = Program.AppName,
            Text = message,
            Buttons = { TaskDialogButton.Close }
        };
        if (owner is not null) TaskDialog.ShowDialog(owner, page);
        else TaskDialog.ShowDialog(page);
    }
}
