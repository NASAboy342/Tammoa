using Tammoa.Models;

namespace Tammoa.Services;

public class CardOptionsService : ICardOptionsService
{
    private readonly IConnectionService _connections;
    private readonly IOllamaClient _ollama;
    private readonly IGeminiClient? _gemini;

    public CardOptionsService(IConnectionService connections, IOllamaClient ollama, IGeminiClient? gemini = null)
    {
        _gemini = gemini;
        _connections = connections;
        _ollama = ollama;
    }

    public async Task<IReadOnlyList<ParamOption>> GetAsync(string source, IReadOnlyDictionary<string, string> query, CancellationToken ct)
    {
        switch (source)
        {
            case "ollama.models":
                if (!query.TryGetValue("connectionId", out var id) || string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Choose a connection first.");
                var models = await _ollama.ListModelsAsync(_connections.GetForUse(id), ct);
                return models.Select(m => new ParamOption(m, m)).ToList();
            case "gemini.models":
                if (!query.TryGetValue("connectionId", out var gid) || string.IsNullOrWhiteSpace(gid)) throw new ArgumentException("Choose a connection first.");
                var gm = await (_gemini ?? throw new InvalidOperationException("Gemini is not available.")).ListModelsAsync(_connections.GetForUse(gid), ct);
                return gm.Select(m => new ParamOption(m, m)).ToList();
            default:
                throw new KeyNotFoundException($"Unknown options source '{source}'.");
        }
    }
}
