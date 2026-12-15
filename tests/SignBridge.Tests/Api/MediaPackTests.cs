using System.Security.Cryptography;
using System.Text.Json;
using SignBridge.Api.Atendimento;

namespace SignBridge.Tests.Api;

public sealed class MediaPackTests
{
    [Fact]
    public void Load_RequiresReviewAndApprovedBytes_AndFallsBackToManualChoices()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory();
        try
        {
            string folder = root.CreateSubdirectory(Path.Combine("test", Catalog.Version)).FullName;
            var hashes = new Dictionary<string, string>();
            void Write(string name, byte[] bytes)
            {
                File.WriteAllBytes(Path.Combine(folder, name), bytes);
                hashes[name] = Convert.ToHexString(SHA256.HashData(bytes));
            }

            // Header fixtures test integrity checks only, not playback or language content.
            foreach (string name in "inicio aviso revisar confirmada aguarde encerrar fechada fora sem-rede resolvido retirar-documento balcao-2 privacidade enquadrar recusa sinalizar".Split(' '))
            {
                Write(name + ".mp4", "0000ftypisom"u8.ToArray());
            }

            var review = new Review(Catalog.Version, "test", "unit-test", true, true, true, true, true, hashes);
            void Publish(Review data) => File.WriteAllBytes(Path.Combine(folder, "review.json"),
                JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web));
            MediaPack? Load() => MediaPack.Load(root.FullName, "test", false, true);
            Publish(review with { DeafReview = false });
            Load().Should().BeNull();
            Publish(review with { Unit = "other" });
            Load().Should().BeNull();
            Publish(review);
            Load()!.Model.Should().BeNull();
            MediaPack.Load(root.FullName, "test", true, true).Should().BeNull();
            var model = new SuggestionModel(Catalog.Version, ["horario"], [new double[144]], 0.01, 0.02);
            Write("model.json", JsonSerializer.SerializeToUtf8Bytes(model, JsonSerializerOptions.Web));
            Publish(review);
            Load()!.Model.Should().BeNull();
            Write("model.json", JsonSerializer.SerializeToUtf8Bytes(model with { Labels = ["retirar-documento"] }, JsonSerializerOptions.Web));
            Publish(review);
            Load()!.Model.Should().NotBeNull();
            MediaPack.Load(root.FullName, "test", false, false)!.Model.Should().BeNull();
            File.WriteAllText(Path.Combine(folder, "sinalizar.mp4"), "corrupt");
            Load()!.Model.Should().BeNull();
            Load()!.Clips.Should().NotContainKey("privacidade");
            File.WriteAllText(Path.Combine(folder, "inicio.mp4"), "0000ftypisom-changed");
            Load().Should().BeNull();
        }
        finally
        {
            root.Delete(true);
        }
    }
}
