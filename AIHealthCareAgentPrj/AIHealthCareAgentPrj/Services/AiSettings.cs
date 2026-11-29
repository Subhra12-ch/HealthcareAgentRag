namespace AIHealthCareAgentPrj.Services;

// Bound from the "AiSettings" section of appsettings.json.
// On Render, set each value as an environment variable, e.g. AiSettings__GeminiApiKey.
public class AiSettings
{
    public const string SectionName = "AiSettings";

    public string InstructionFile { get; set; } = "agentinstruction.md";

    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = "gemini-3.5-flash-lite";
    public int GeminiMaxOutputTokens { get; set; } = 1024;

    public string PineconeApiKey { get; set; } = string.Empty;
    public string PineconeIndexName { get; set; } = "healthcare";
    public string PineconeNamespace { get; set; } = "healthcare";
    public int PineconeTopK { get; set; } = 3;
    public double PineconeMinScore { get; set; } = 0.25;
}
