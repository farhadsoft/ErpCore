using System.Reflection;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Metadata.Contracts;

namespace ErpCore.Modules.Ai.Tests.Compiler;

// Design 4: a patch is previewed only after the permission check, so PatchVerifier is the one Ai type that may hold the previewer.
public sealed class PreviewerGateTests
{
    [Fact]
    public void Only_the_patch_verifier_depends_on_the_overlay_previewer()
    {
        var holders = typeof(PatchVerifier).Assembly
            .GetTypes()
            .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .SelectMany(constructor => constructor.GetParameters())
                    .Any(parameter => parameter.ParameterType == typeof(IOverlayPreviewer))
                || type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                    .Any(field => field.FieldType == typeof(IOverlayPreviewer)))
            .Select(type => type.FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal([typeof(PatchVerifier).FullName], holders);
    }
}
