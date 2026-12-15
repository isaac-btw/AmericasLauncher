// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

var root = Directory.CreateTempSubdirectory();
try
{
    var src = root.CreateSubdirectory("input").FullName;
    var gpu = root.CreateSubdirectory(@"crates\larp-gpu\src").FullName;
    var output = Path.Combine(root.FullName, "output");
    var standalone = Path.Combine(gpu, "retired_shaders.rs");
    var inline = Path.Combine(gpu, "shader_replace.rs");
    const string retired = "adc5c689b0552cc2.mesh";
    const string active = "0000caed66eea3b1.compute";
    const string list = "const RETIRED: &[&str] = &[\""+retired+"\",];";
    foreach (var stem in new[] { retired, active })
        File.WriteAllText(Path.Combine(src, stem + ".dxil"), stem);

    void Check(string repo, bool success, string excluded = retired, bool allowMissingList = false)
    {
        var ok = VodkaShaderPack.Install(src, output, repo, Console.WriteLine, allowMissingList);
        if (ok != success) throw new Exception(repo);
        foreach (var stem in new[] { retired, active })
            if (File.Exists(Path.Combine(output, "shader-replace", stem + ".dxil")) != (stem != excluded))
                throw new Exception(stem);
    }

    File.WriteAllText(inline, list);
    Check(root.FullName, true);
    File.WriteAllText(standalone, list.Replace(retired, active));
    Check(root.FullName, true, active);
    File.WriteAllText(standalone, "no list");
    Check(root.FullName, false, active);
    File.Delete(standalone);
    File.Delete(inline);
    Check(root.FullName, false, active);
    Check(root.FullName, true, "", allowMissingList: true);
    File.WriteAllText(inline, "// Legacy replacement code");
    Check(root.FullName, true, "", allowMissingList: true);
    File.WriteAllText(inline, "const RETIRED: broken");
    Check(root.FullName, false, "", allowMissingList: true);
    foreach (var repo in args) Check(repo, true);
    Console.WriteLine("PASS");
}
finally { root.Delete(true); }
