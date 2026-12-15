using System.Security.Cryptography;
using System.Text.Json;

namespace SignBridge.Api.Atendimento;

public sealed record CatalogPair(string Id, string Question, string Reply, string Answer);

public static class Catalog
{
    public const string Version = "recepcao-1";
    public static IReadOnlyList<CatalogPair> Items { get; } = Array.AsReadOnly<CatalogPair>(
    [
        new("retirar-documento", "Onde retiro meu documento?", "balcao-2", "Retirada no balcão 2"),
        new("horario", "Qual é o horário de retirada?", "manha", "Retirada das 8h às 12h"),
        new("recepcao", "Onde fica a recepção?", "entrada", "Na entrada principal, à esquerda"),
        new("repetir", "Pode repetir a orientação?", "repeticao", "Repetir a última resposta"),
    ]);

    public static bool Accepts(string item, IReadOnlyList<Turn> turns, bool expanded)
    {
        if (turns.Count % 2 == 0)
        {
            return item == Items[0].Id || (expanded && Items.Any(p => p.Id == item) &&
                (item != "repetir" || turns.Count >= 2));
        }

        string question = turns[^1].Item;
        return question == "repetir" ? turns.Count >= 3 && turns[^2].Item == item :
            Items.Any(p => p.Id == question && p.Reply == item);
    }
}

public sealed record Review(string Version, string Unit, string ApprovalReference, bool Authorized,
    bool DeafReview, bool TwoDevices, bool Comprehension, bool CameraApproved,
    Dictionary<string, string> Hashes);

public sealed record MediaPack(Dictionary<string, byte[]> Clips, JsonElement? Model)
{
    // Every option is preloaded together. No draft-dependent request reaches the server.
    public static MediaPack? Load(string? root, string unit, bool expanded, bool camera)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        string folder = Path.Combine(root, unit, Catalog.Version);
        try
        {
            Review? review = JsonSerializer.Deserialize<Review>(
                File.ReadAllBytes(Path.Combine(folder, "review.json")), JsonSerializerOptions.Web);
            if (review == null || review.Version != Catalog.Version || review.Unit != unit ||
                !review.Authorized || !review.DeafReview || !review.TwoDevices || !review.Comprehension ||
                string.IsNullOrWhiteSpace(review.ApprovalReference) || review.Hashes == null)
            {
                return null;
            }

            List<string> names = ["inicio", "revisar", "confirmada", "aguarde", "encerrar", "fechada",
                "fora", "sem-rede", "resolvido", "retirar-documento", "balcao-2"];
            if (expanded)
            {
                names.AddRange(["horario", "manha", "recepcao", "entrada", "repetir"]);
            }

            bool useModel = camera && review.CameraApproved;
            if (useModel)
            {
                names.AddRange(["privacidade", "enquadrar", "recusa", "sinalizar"]);
            }

            var clips = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long total = 0;
            byte[] ReadApproved(string file)
            {
                string path = Path.Combine(folder, file);
                long length = new FileInfo(path).Length;
                total += length;
                if (length is <= 0 or > 4_000_000 || total > 24_000_000)
                {
                    throw new InvalidDataException();
                }

                byte[] bytes = File.ReadAllBytes(path);
                if (!review.Hashes.TryGetValue(file, out string? hash) ||
                    !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), hash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException();
                }

                return bytes;
            }

            foreach (string name in names)
            {
                clips[name] = ReadApproved(name + ".mp4");
            }

            JsonElement? model = useModel ? JsonSerializer.Deserialize<JsonElement>(ReadApproved("model.json")) : null;
            return new MediaPack(clips, model);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }
}
