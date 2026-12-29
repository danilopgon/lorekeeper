namespace Api.Modules.Sources.Application.Notion;

/// <summary>Whether the installation has a Notion token (`09`); the token itself never leaves Infrastructure (`07`).</summary>
public interface INotionSettings
{
    bool IsConfigured { get; }
}
