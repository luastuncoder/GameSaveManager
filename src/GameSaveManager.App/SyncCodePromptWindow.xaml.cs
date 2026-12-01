using System.Windows;
using System.Windows.Input;
using GameSaveManager.App.Theme;

namespace GameSaveManager.App;

/// <summary>
/// Dark WPF prompt dialog (sync-code paste, new-folder naming).
/// Pre-fills from the clipboard when launched by the paste flow.
/// </summary>
public partial class SyncCodePromptWindow : Window
{
    public string SyncCodeText { get; private set; } = string.Empty;

    public string PromptText
    {
        get => PromptLabel.Text;
        set => PromptLabel.Text = value;
    }

    public string ConfirmButtonText
    {
        get => BtnConfirm.Content.ToString() ?? string.Empty;
        set => BtnConfirm.Content = value;
    }

    public SyncCodePromptWindow(string prefilledText)
    {
        InitializeComponent();
        WpfDarkTitleBarHelper.ApplyDarkTitleBar(this);
        TxtInput.Text = prefilledText;

        BtnConfirm.Click += (_, _) =>
        {
            SyncCodeText = TxtInput.Text;
            DialogResult = true;
            Close();
        };
        BtnCancel.Click += (_, _) => Close();
        WindowChromeBehaviors.Attach(this, TitleBarCaption, BtnMinimizeWin, BtnMaximizeWin, BtnCloseWin);

        Loaded += (_, _) =>
        {
            TxtInput.Focus();
            TxtInput.SelectAll();
        };
        TxtInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }
}
