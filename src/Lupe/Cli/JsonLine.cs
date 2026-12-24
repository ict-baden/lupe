// SPDX-License-Identifier: MIT
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lupe.Core.Model;

namespace Lupe.Cli;

/// <summary>
/// Eine Ausgabezeile von <c>lesen --json</c>: ein Bild als JSON-Objekt (JSON Lines). Die Feldnamen gehören zur zugesagten
/// Schnittstelle der Befehlszeile – umbenennen oder weglassen nur mit einer neuen Hauptversion.
/// </summary>
/// <remarks>
/// Zeichen außerhalb von ASCII stehen als \uXXXX da. So kommt der Inhalt durch jede Codepage der Konsole und jede Pipe
/// unverändert an; die gewöhnliche Ausgabe verliert dort Zeichen (siehe <see cref="ConsoleSession"/>).
/// </remarks>
internal static class JsonLine
{
    // Nur so viel maskieren wie nötig, Links mit & und + bleiben lesbar; die Ausgabe landet nicht in HTML
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="file">Voller Pfad des Bildes.</param>
    /// <param name="error">Warum sich das Bild nicht lesen ließ, sonst null (auch wenn kein Code darin ist).</param>
    public static string Format(string file, IReadOnlyList<DecodedCode> codes, string? error)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Options))
        {
            json.WriteStartObject();
            json.WriteString("file", file);
            json.WriteStartArray("codes");
            foreach (var code in codes)
            {
                json.WriteStartObject();
                json.WriteString("format", code.Format);
                json.WriteString("text", code.Text);
                json.WriteStartArray("points");
                foreach (var (x, y) in code.Points)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue((int)MathF.Round(x));
                    json.WriteNumberValue((int)MathF.Round(y));
                    json.WriteEndArray();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteString("error", error);
            json.WriteEndObject();
        }
        return AsciiOnly(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>Andere Zeichen gibt es nur innerhalb der Texte – dort ist \uXXXX dasselbe (Emoji als Surrogatpaar).</summary>
    private static string AsciiOnly(string json)
    {
        if (!json.Any(c => c >= 0x7F)) return json;
        var sb = new StringBuilder(json.Length + 32);
        foreach (var c in json)
        {
            if (c < 0x7F) sb.Append(c);
            else sb.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
