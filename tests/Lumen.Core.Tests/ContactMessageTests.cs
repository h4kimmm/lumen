using Lumen.Core.Contact;

namespace Lumen.Core.Tests;

public class ContactMessageTests
{
    private static ContactMessage Message(string text, string name = "") => new("Idea", text, name, "LUMEN 0.1.0");

    [Fact]
    public void Body_skips_empty_parts_and_uses_mail_line_endings()
    {
        Assert.Equal("Ciao\r\nmondo\r\n\r\nLUMEN 0.1.0", Message(" Ciao\rmondo\r", "  ").Body);
        Assert.Equal("Ciao\r\n\r\nAda\r\n\r\nLUMEN 0.1.0", Message("Ciao", "Ada").Body);
    }

    [Fact]
    public void Special_characters_survive_the_link_and_add_no_fields()
    {
        var message = Message("Perché 100% & così?\r&bcc=altri@example.com #1 + 😀");
        var link = message.MailLink("prova@example.com")!;
        Assert.StartsWith("mailto:prova@example.com?", link.OriginalString);
        var fields = link.OriginalString.Split('?', 2)[1].Split('&').Select(f => f.Split('=')).ToDictionary(f => f[0], f => Uri.UnescapeDataString(f[1]));
        Assert.Equal(["body", "subject"], fields.Keys.Order());
        Assert.Equal("LUMEN: Idea", fields["subject"]);
        Assert.Equal(message.Body, fields["body"]);
    }

    [Fact]
    public void Too_long_messages_are_refused_instead_of_cut()
    {
        Assert.NotNull(Message(new string('a', 1500)).MailLink("prova@example.com"));
        Assert.Null(Message(new string('è', 500)).MailLink("prova@example.com"));
    }
}
