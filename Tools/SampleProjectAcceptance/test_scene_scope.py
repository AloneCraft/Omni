"""Run the actual scene selection method independently of the Unity Editor."""
import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[2]
out = root / 'TestResults/SampleProjects/20261106-scene-scope-contract-01'
out.mkdir(parents=True, exist_ok=False)
source = (root / 'Tools/SampleProjectAcceptance/SampleAcceptance.cs').read_text(encoding='utf-8')
start = source.index('    static string Exclusion(string path)')
end = source.index('\n    static void Run(string mode)', start)
method = source[start:end]
probe = '''using System;
class Test {
''' + method + '''
static int Main() {
  string[] userScenes = {
    "Assets/Samples/HDRPFeatureExampleScene.unity", "Assets/Samples/TerrainHDRP.unity",
    "Assets/HDRP/Scene.unity", "Assets/BiRP/Scene.unity", "Assets/Samples/Normal.unity"
  };
  foreach (string path in userScenes)
    if (Exclusion(path) != null) throw new Exception("Sample scene was excluded: " + path);
  foreach (string path in new[] { "Assets/OmniAcceptance/generated.unity", "Assets/BuildTools/generated.unity", "Assets/Radial/generated.unity" })
    if (Exclusion(path) == null) throw new Exception("Generated fixture was included: " + path);
  Console.WriteLine("Passed: sample scene names remain eligible; known generated fixtures are excluded");
  return 0;
}}
'''
(out / 'Probe.cs').write_text(probe, encoding='utf-8')
refs = Path(r'C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref\9.0.16\ref\net9.0')
dotnet = r'C:\Program Files\dotnet\dotnet.exe'
csc = r'C:\Program Files\dotnet\sdk\9.0.314\Roslyn\bincore\csc.dll'
args = ['-nologo', '-nostdlib+', '-target:exe', '-out:"' + str(out / 'probe.dll') + '"']
args += ['-reference:"' + str(p) + '"' for p in refs.glob('*.dll')]
args += ['"' + str(out / 'Probe.cs') + '"']
(out / 'compile.rsp').write_text('\n'.join(args), encoding='utf-8')
(out / 'probe.runtimeconfig.json').write_text('{"runtimeOptions":{"tfm":"net9.0","framework":{"name":"Microsoft.NETCore.App","version":"9.0.0"}}}', encoding='utf-8')
subprocess.run([dotnet, csc, '@' + str(out / 'compile.rsp')], check=True, creationflags=subprocess.CREATE_NO_WINDOW)
sys.exit(subprocess.run([dotnet, str(out / 'probe.dll')], creationflags=subprocess.CREATE_NO_WINDOW).returncode)
