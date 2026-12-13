using Omni.VersionedConversion;
public sealed class ProfileConverterEntry : IVersionedShaderConverter, IVersionedShaderGraphConverter
{
    public ShaderConversionResult Patch(string source, string path, string name, IShaderSourceAccess files) =>
        new Omni.Editor.Manager.Radial.VersionedShaderConverter().Patch(source, path, name, files);
    public byte[] ConvertGraph(byte[] source, string destination, string category)
    {
        var bytes = Omni.ActiveGraph.OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
        return string.IsNullOrEmpty(category) ? bytes : Omni.ActiveGraph.OmniShaderGraphInjector.SetGraphCategory(bytes, category);
    }
    public void WriteGraphFunctions(byte[] source) => Omni.ActiveGraph.OmniShaderGraphInjector.WriteFullscreenFunctionWrappers(source);
}