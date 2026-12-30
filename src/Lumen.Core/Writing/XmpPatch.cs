using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Lumen.Core.Writing;

/// <summary>Aggiorna il blocco XMP, dove molti programmi cercano per primi tag, descrizione, autore e data.</summary>
internal static class XmpPatch
{
    private static readonly XNamespace X = "adobe:ns:meta/", Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#", Dc = "http://purl.org/dc/elements/1.1/",
        Exif = "http://ns.adobe.com/exif/1.0/", Photoshop = "http://ns.adobe.com/photoshop/1.0/", Xmp = "http://ns.adobe.com/xap/1.0/";

    /// <param name="packet">Il blocco già nel file, o null.</param>
    /// <returns>Null se non serve un blocco: senza tag bastano i dati EXIF.</returns>
    public static byte[]? Apply(byte[]? packet, FileDetails details)
    {
        if (packet is null && details.Tags is not { Count: > 0 }) return null;
        XDocument document;
        try { document = packet is null ? Empty() : Read(packet); }
        catch (XmlException e) { throw new InvalidDataException("Dati XMP non riconosciuti.", e); }
        var rdf = document.Descendants(Rdf + "RDF").FirstOrDefault() ?? throw new InvalidDataException("Dati XMP non riconosciuti.");
        var about = rdf.Elements(Rdf + "Description").FirstOrDefault();
        if (about is null) rdf.Add(about = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", "")));

        if (details.Tags is { } tags) Set(Dc + "subject", tags.Count == 0 ? null : new XElement(Rdf + "Bag", tags.Select(t => new XElement(Rdf + "li", t))));
        if (details.Description is { } text) Set(Dc + "description", new XElement(Rdf + "Alt", new XElement(Rdf + "li", new XAttribute(XNamespace.Xml + "lang", "x-default"), text)));
        if (details.Author is { } author) Set(Dc + "creator", new XElement(Rdf + "Seq", new XElement(Rdf + "li", author)));
        // Una copia vecchia della data o del luogo contraddirebbe quella appena scritta nei dati EXIF.
        if (details.TakenAt is not null) foreach (var name in new[] { Exif + "DateTimeOriginal", Exif + "DateTimeDigitized", Photoshop + "DateCreated", Xmp + "CreateDate" }) Set(name, null);
        if (details.Latitude is not null) foreach (var name in new[] { Exif + "GPSLatitude", Exif + "GPSLongitude", Exif + "GPSAltitude", Exif + "GPSAltitudeRef" }) Set(name, null);

        return [.. "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n"u8, .. Encoding.UTF8.GetBytes(document.Root!.ToString(SaveOptions.DisableFormatting)), .. "\n<?xpacket end=\"w\"?>"u8];

        void Set(XName name, XElement? value)
        {
            foreach (var part in rdf.Elements(Rdf + "Description"))
            {
                part.Attribute(name)?.Remove();
                part.Elements(name).Remove();
            }
            if (value is not null) about.Add(new XElement(name, value));
        }
    }

    private static XDocument Empty() => new(new XElement(X + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", X),
        new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf), new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""), new XAttribute(XNamespace.Xmlns + "dc", Dc)))));

    private static XDocument Read(byte[] packet)
    {
        var text = Encoding.UTF8.GetString(packet).Trim('\0', '\uFEFF', ' ', '\n', '\r', '\t');
        // Il blocco può arrivare da chiunque: niente definizioni esterne.
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, ConformanceLevel = ConformanceLevel.Document });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }
}
