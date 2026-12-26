using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EasyEDA_Loader
{
    // The rows shown beside the previews.
    public static class PartDetails
    {
        // Shown under their own names above the specifications, or of no use to the reader.
        private static readonly HashSet<string> NotSpecifications = new(StringComparer.OrdinalIgnoreCase)
        {
            "Manufacturer", "Manufacturer Part", "Supplier", "Supplier Part", "Supplier Footprint",
            "LCSC Part Name", "JLCPCB Part Class", "Datasheet", "Description"
        };

        // What the part is, and its stock and price.
        public static List<KeyValuePair<string, string>> GetSummary(EasyedaApi.PartInfo part)
        {
            var rows = new List<KeyValuePair<string, string>>();
            void Add(string name, string value)
            {
                if (!string.IsNullOrWhiteSpace(value) && value.Trim() != "-")
                    rows.Add(new KeyValuePair<string, string>(name, value.Trim()));
            }

            if (part == null) return rows;
            var attributes = part.Info?.Parameters ?? new Dictionary<string, string>();
            string Attribute(string name) => attributes.TryGetValue(name, out var value) ? value : null;
            string First(params string[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

            Add("Manufacturer", First(part.Manufacturer, Attribute("Manufacturer")));
            Add("Part number", First(part.Name, Attribute("Manufacturer Part")));
            Add("Package", First(part.Package, Attribute("Supplier Footprint")));
            Add("LCSC number", part.Part);
            Add("LCSC stock", part.Stock?.ToString("N0", CultureInfo.CurrentCulture));
            Add("LCSC price", part.Price);
            Add("JLCPCB class", (Attribute("JLCPCB Part Class") ?? "").Replace(" Part", ""));
            return rows;
        }

        public static List<KeyValuePair<string, string>> GetSpecifications(EasyedaApi.PartInfo part) =>
            (part?.Info?.Parameters ?? new Dictionary<string, string>())
                .Where(attribute => !NotSpecifications.Contains(attribute.Key) && !string.IsNullOrWhiteSpace(attribute.Value))
                .ToList();

        public static Uri GetDatasheet(EasyedaApi.PartInfo part)
        {
            string link = null;
            part?.Info?.Parameters?.TryGetValue("Datasheet", out link);
            return Uri.TryCreate(link, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
        }
    }
}
