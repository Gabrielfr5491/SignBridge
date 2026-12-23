using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Via1;

namespace SignBridge.Api.Hubs;

/// <summary>What a person can answer about the signs the camera saw, alone in the translator or in a room.</summary>
public abstract class SignReadingHub(Via1SessionCoordinator reading) : Hub
{
    private const int MostTyped = 60;

    /// <summary>The person picks which sign the camera saw. Gives back the signs in a row with that one decided.</summary>
    public Task<Via1SignRun?> ChooseSign(long signId, string gloss, string? targetLanguage = "pt-BR") =>
        Task.FromResult(reading.ChooseSign(Context.ConnectionId, signId, gloss ?? "", targetLanguage ?? "pt-BR"));

    /// <summary>It was a word the person spelled with the hand. Gives back the signs in a row with that one decided.</summary>
    public Task<Via1SignRun?> ChooseWord(long signId, string word, string? targetLanguage = "pt-BR") =>
        Task.FromResult(reading.ChooseWord(Context.ConnectionId, signId, word ?? "", targetLanguage ?? "pt-BR"));

    /// <summary>What the camera took for a sign was not one.</summary>
    public Task<Via1SignRun?> RemoveSign(long signId, string? targetLanguage = "pt-BR") =>
        Task.FromResult(reading.RemoveSign(Context.ConnectionId, signId, targetLanguage ?? "pt-BR"));

    /// <summary>Signs whose text starts with what the person typed.</summary>
    /// <remarks>An array: MessagePack does not know the lists the compiler makes for other return types.</remarks>
    public Task<Via1SignSuggestion[]> FindSigns(string typed, string? targetLanguage = "pt-BR") =>
        Task.FromResult<Via1SignSuggestion[]>([.. reading.FindSigns(
            typed is { Length: > MostTyped } ? typed[..MostTyped] : typed ?? "", targetLanguage ?? "pt-BR")]);

    /// <summary>What was read so far was sent or erased. The person may already be signing the next message.</summary>
    /// <param name="touched">The person touched the screen for it, and the hand is going down.</param>
    public Task EndMessage(bool touched)
    {
        reading.EndMessage(Context.ConnectionId, touched);
        return Task.CompletedTask;
    }

    /// <summary>Another person is going to sign.</summary>
    public Task ForgetSigns()
    {
        reading.ForgetSigns(Context.ConnectionId);
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        reading.RemoveConnection(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
