namespace Lumen.Core.Contact;

/// <summary>Un messaggio per chi sviluppa LUMEN, da aprire nel programma di posta di chi scrive.</summary>
public sealed record ContactMessage(string Topic, string Message, string Name, string Details)
{
    /// <summary>Oltre questa misura Windows o il programma di posta possono tagliare il testo senza avvisare.</summary>
    public const int MaxLinkLength = 2000;

    public string Subject => $"LUMEN: {Topic}";

    public string Body => string.Join("\r\n\r\n",
        new[] { Message, Name, Details }.Select(Normalize).Where(part => part.Length > 0));

    /// <summary>Il collegamento mailto, o null se il messaggio è troppo lungo per passarci.</summary>
    public Uri? MailLink(string address)
    {
        var link = $"mailto:{address}?subject={Uri.EscapeDataString(Subject)}&body={Uri.EscapeDataString(Body)}";
        return link.Length <= MaxLinkLength ? new Uri(link) : null;
    }

    // Le caselle di testo di WinUI separano le righe con il solo \r, la posta vuole \r\n.
    private static string Normalize(string text) => text.Trim().ReplaceLineEndings("\r\n");
}
