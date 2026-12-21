namespace ErpCore.Contracts.V1;

public sealed record IndustryTemplateDescriptor(string TemplateId, string Name);

public interface IIndustryTemplateProvider
{
    IReadOnlyList<IndustryTemplateDescriptor> Templates { get; }

    Task<Stream> OpenTemplateAsync(string templateId, CancellationToken cancellationToken);
}
