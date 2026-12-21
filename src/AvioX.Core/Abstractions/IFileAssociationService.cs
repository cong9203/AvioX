namespace AvioX.Core.Abstractions;

public interface IFileAssociationService
{
    IReadOnlyList<string> SupportedExtensions { get; }

    bool IsRegistered();

    void Register();

    void Unregister();
}
