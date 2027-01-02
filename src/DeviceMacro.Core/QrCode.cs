using System.Globalization;
using System.Numerics;
using System.Text;
using ZXingCpp;

namespace DeviceMacro.Core;

/// <summary>How much of a QR code can be hidden or broken before it can't be read.</summary>
public enum QrLevel { Auto, L, M, Q, H }

/// <summary>Makes the squares of a QR code. It works on this computer, and the code never stops working, because nothing stands between it and its content.</summary>
public static class QrCode
{
    /// <summary>The squares by row and column, without the empty edge around them.</summary>
    public static bool[,] Make(string text, QrLevel level = QrLevel.M)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Write first what the code has in it.");
        try
        {
            string options = $"EcLevel={(level == QrLevel.Auto ? QrLevel.M : level)}";
            // Plain letters go in as they are. With others the code says that it is UTF-8, so that no phone has to guess.
            bool plain = text.All(char.IsAscii);
            using var how = new CreatorOptions(BarcodeFormat.QRCode, options + (plain ? "" : ",ECI=UTF-8"));
            // ZXing-C++ 0.5.7 gets other letters wrong as text: it cuts the end off, and in Windows it stops. As bytes they go in right.
            using var code = plain ? new Barcode(text, how) : new Barcode(Encoding.UTF8.GetBytes(text), how);
            if (code.Text != text) throw new InvalidOperationException("The code did not get all of the text.");
            using var look = new WriterOptions { Scale = 1, AddQuietZones = false };
            using var image = code.ToImage(look);
            byte[] all = image.ToArray();
            var squares = new bool[image.Height, image.Width];
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++) squares[y, x] = all[y * image.Width + x] < 128;
            return squares;
        }
        catch (Exception e) when (e is not InvalidOperationException and not DllNotFoundException)
        {
            throw new InvalidOperationException("There is too much text for a QR code. Make it shorter.", e);
        }
    }

    /// <summary>A black and white picture of a code, with the empty edge that readers need, at least 400 pixels wide.</summary>
    public static Picture Draw(string text)
    {
        const int edge = 4, least = 400;
        var squares = Make(text);
        int count = squares.GetLength(0) + 2 * edge, size = Math.Max(4, (least + count - 1) / count), side = count * size;
        var pixels = new byte[side * side * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                if (y / size - edge is >= 0 and var row && x / size - edge is >= 0 and var column && row < squares.GetLength(0) && column < squares.GetLength(1) && squares[row, column])
                    pixels.AsSpan((y * side + x) * 4, 3).Clear();
        return new(side, side, pixels);
    }
}

/// <summary>Writes things in the way that phones understand them in a QR code.</summary>
public static class QrText
{
    public static string Link(string address)
    {
        address = address.Trim();
        // Phones show an address without this as plain text.
        int colon = address.IndexOf(':');
        bool whole = address.Contains("://") || colon > 0 && !address[..colon].Contains('.') && !address[..colon].Contains('/') && !(colon + 1 < address.Length && char.IsAsciiDigit(address[colon + 1]));
        return address.Length == 0 || whole ? address : "https://" + address;
    }

    public static string Email(string to, string subject, string message)
    {
        if (to.Trim().Length == 0) return "";
        string[] more = [.. new[] { ("subject", subject), ("body", message) }.Where(p => p.Item2.Length > 0).Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2)}")];
        return $"mailto:{to.Trim()}" + (more.Length > 0 ? "?" + string.Join('&', more) : "");
    }

    static string Number(string phone) => new([.. phone.Where(c => char.IsAsciiDigit(c) || c is '+' or '*' or '#')]);
    public static string Phone(string phone) => Number(phone) is { Length: > 0 } n ? "tel:" + n : "";
    public static string Sms(string phone, string message) => Number(phone) is { Length: > 0 } n ? $"SMSTO:{n}:{message}" : "";

    /// <param name="kind">WPA, WEP, or nothing for an open network.</param>
    public static string Wifi(string name, string password, string kind, bool hidden)
    {
        if (name.Length == 0) return "";
        static string Safe(string s) => string.Concat(s.Select(c => c is '\\' or ';' or ',' or ':' or '"' ? $"\\{c}" : c.ToString()));
        return $"WIFI:T:{(kind.Length == 0 ? "nopass" : kind)};S:{Safe(name)};" + (kind.Length == 0 ? "" : $"P:{Safe(password)};") + (hidden ? "H:true;" : "") + ";";
    }

    /// <summary>An address or coordinates, opened in the map of the phone.</summary>
    public static string Place(string place) => place.Trim() is { Length: > 0 } p ? "https://maps.google.com/?q=" + Uri.EscapeDataString(p).Replace("%2C", ",").Replace("%20", "+") : "";

    static string Safe(string s) => s.Trim().Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");

    public static string Contact(string first, string last, string company, string title, string mobile, string phone, string email, string web, string street, string zip, string city, string country)
    {
        if ((first + last + company).Trim().Length == 0) return "";
        var t = new StringBuilder("BEGIN:VCARD\nVERSION:3.0\n");
        void Line(string name, string value)
        {
            if (value.Trim().Length > 0) t.Append(name).Append(':').Append(value).Append('\n');
        }
        string name = $"{first.Trim()} {last.Trim()}".Trim();
        t.Append($"N:{Safe(last)};{Safe(first)};;;\n");
        Line("FN", Safe(name.Length > 0 ? name : company));
        Line("ORG", Safe(company));
        Line("TITLE", Safe(title));
        Line("TEL;TYPE=CELL", Number(mobile));
        Line("TEL;TYPE=WORK,VOICE", Number(phone));
        Line("EMAIL", Safe(email));
        Line("URL", web.Trim().Length > 0 ? Link(web) : "");
        if ((street + zip + city + country).Trim().Length > 0) t.Append($"ADR:;;{Safe(street)};{Safe(city)};;{Safe(zip)};{Safe(country)}\n");
        return t.Append("END:VCARD").ToString();
    }

    public static string Event(string title, string place, DateTime start, DateTime end)
    {
        if (title.Trim().Length == 0) return "";
        if (end < start) throw new InvalidOperationException("The event ends before it starts.");
        // Without a time zone it is the clock of the place where the phone is.
        static string At(DateTime t) => t.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        return $"BEGIN:VCALENDAR\nVERSION:2.0\nBEGIN:VEVENT\nSUMMARY:{Safe(title)}\n{(place.Trim().Length > 0 ? $"LOCATION:{Safe(place)}\n" : "")}DTSTART:{At(start)}\nDTEND:{At(end)}\nEND:VEVENT\nEND:VCALENDAR";
    }

    /// <param name="coin">Such as bitcoin, ethereum or litecoin.</param>
    public static string Payment(string coin, string address, string amount)
    {
        address = address.Trim();
        if (address.Length == 0) return "";
        // Some wallets give the address with the name of the coin in front.
        if (!address.StartsWith(coin + ":", StringComparison.OrdinalIgnoreCase)) address = $"{coin}:{address}";
        if (amount.Trim().Length == 0) return address;
        if (!decimal.TryParse(amount.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal much) || much <= 0) throw new InvalidOperationException("The amount is not a number.");
        // Ethereum counts in the smallest part of the coin.
        if (coin == "ethereum") return $"{address}?value={new BigInteger(much * 1_000_000_000m) * 1_000_000_000}";
        return $"{address}?amount={much.ToString("0.########", CultureInfo.InvariantCulture)}";
    }
}
