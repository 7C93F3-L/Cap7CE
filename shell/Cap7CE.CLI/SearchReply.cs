using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Cap7CE.Core.Catalog;

namespace Cap7CE.CLI;

internal sealed record SearchReply(int ExitCode, object Value)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public string Encode() => Value as string ?? JsonSerializer.Serialize(Value, Json);
    public static SearchReply Error(string code, string message, int exit = 3) => new(exit, new { ok = false, code, message });
    public static SearchReply Invalid(string message) => Error("invalid_request", message, 2);

    public SearchReply Bounded()
    {
        using var buffer = new BatchBuffer();
        JsonSerializer.Serialize(buffer, Value, Json);
        return new(ExitCode, Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
    }

    private sealed class BatchBuffer : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Length + count > CatalogV2Database.SearchReader.MaximumResponseBytes) throw new CatalogResponseLimitException();
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Length + buffer.Length > CatalogV2Database.SearchReader.MaximumResponseBytes) throw new CatalogResponseLimitException();
            base.Write(buffer);
        }
    }
}
