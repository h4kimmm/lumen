using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Lumen.App.Services;
using Lumen.Core.Contact;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Lumen.App.Dialogs;

/// <summary>Prepara un messaggio per chi sviluppa LUMEN. A spedirlo è il programma di posta di chi scrive.</summary>
public sealed partial class ContactDialog : ContentDialog
{
    private const string Address = "h4kimbara@gmail.com";

    private bool _handedOver;

    public ContactDialog()
    {
        InitializeComponent();
        Title = Texts.Get("Contact");
        PrimaryButtonText = Texts.Get("ContactOpenMail");
        SecondaryButtonText = Texts.Get("ContactCopy");
        CloseButtonText = Texts.Get("Cancel");
        Note.Text = Texts.Format("ContactNote", Address);
    }

    private void OnOpenMail(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // La finestra resta aperta: se la posta non si apre, il testo non va perso.
        args.Cancel = true;
        if (Compose() is not { } message) return;
        if (message.MailLink(Address) is not { } link)
        {
            Tell(InfoBarSeverity.Error, Texts.Format("ContactTooLong", Address));
            return;
        }
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(link.OriginalString) { UseShellExecute = true });
            HandedOver(Texts.Get("ContactOpened"));
        }
        catch (Win32Exception e)
        {
            Log.Write(e);
            Tell(InfoBarSeverity.Error, Texts.Format("ContactNoMail", Address));
        }
    }

    private void OnCopy(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (Compose() is not { } message) return;
        try
        {
            var data = new DataPackage();
            data.SetText(message.Body);
            Clipboard.SetContent(data);
            Clipboard.Flush();
            HandedOver(Texts.Format("ContactCopied", Address));
        }
        catch (COMException e)
        {
            Log.Write(e);
            Tell(InfoBarSeverity.Error, Texts.Get("ContactCopyFailed"));
        }
    }

    private ContactMessage? Compose()
    {
        if (string.IsNullOrWhiteSpace(Message.Text))
        {
            Tell(InfoBarSeverity.Error, Texts.Get("ContactEmpty"));
            Message.Focus(FocusState.Programmatic);
            return null;
        }
        var version = typeof(ContactDialog).Assembly.GetName().Version!.ToString(3);
        return new((string)((ComboBoxItem)Topic.SelectedItem).Content, Message.Text, Sender.Text,
            $"LUMEN {version}, Windows {Environment.OSVersion.Version}");
    }

    private void HandedOver(string text)
    {
        _handedOver = true;
        CloseButtonText = Texts.Get("Close");
        Tell(InfoBarSeverity.Success, text);
    }

    private void Tell(InfoBarSeverity severity, string text)
    {
        // Chiudere e riaprire fa leggere anche il secondo avviso all'Assistente vocale.
        Status.IsOpen = false;
        Status.Severity = severity;
        Status.Message = text;
        Status.IsOpen = true;
    }

    /// <summary>Chi annulla ritrova il testo alla riapertura; chi lo ha già passato alla posta riparte da zero.</summary>
    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        Status.IsOpen = false;
        if (!_handedOver) return;
        _handedOver = false;
        Message.Text = "";
        CloseButtonText = Texts.Get("Cancel");
    }
}
