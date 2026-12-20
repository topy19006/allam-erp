namespace AllamErp.Application.Abstractions;

public interface IDocumentSequenceService
{
    /// <summary>Returns the next sequential number for a document type in the given year. Never derived from the clock.</summary>
    Task<string> NextAsync(string docType, int year, CancellationToken cancellationToken = default);
}
