using Omni.VersionedConversion;
public sealed class ProfileConverterEntry : IVersionedShaderConverter, IVersionedShaderGraphConverter, IStandardBrgShaderConverter
{
    public bool TryBuildStandardBrgShader(string source, string generatedName, out string text, out string reason) =>
        new Omni.Editor.Manager.Radial.VersionedShaderConverter().TryBuildStandardBrgShader(source, generatedName, out text, out reason);

    public ShaderConversionResult Patch(string source, string path, string name, IShaderSourceAccess files) =>
        new Omni.Editor.Manager.Radial.VersionedShaderConverter().Patch(source, path, name, files);
    public byte[] ConvertGraph(byte[] source, string destination, string category)
    {
        var bytes = Omni.ActiveGraph.OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
        return string.IsNullOrEmpty(category) ? bytes : Omni.ActiveGraph.OmniShaderGraphInjector.SetGraphCategory(bytes, category);
    }
    public void WriteGraphFunctions(byte[] source) => Omni.ActiveGraph.OmniShaderGraphInjector.WriteFullscreenFunctionWrappers(source);
}