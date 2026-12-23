using Mono.Cecil;
using Mono.Cecil.Cil;

// CountSkiaObjects <directory>: for tests. skiko reports every native object it creates and frees to its Stats object,
// which does nothing in the CLR port. This changes the DotKtX.JetBrains.Skiko.dll in the directory so that it counts them,
// and puts LiveObjects.dll next to it. SceneLib logs the counts with -p:CountSkiaObjects=true.
var skiko = Path.Combine(args[0], "DotKtX.JetBrains.Skiko.dll");
File.Copy(typeof(LiveObjects).Assembly.Location, Path.Combine(args[0], "LiveObjects.dll"), overwrite: true);
using (var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(skiko))))
{
    var stats = module.GetType("org.jetbrains.skia.impl.Stats");
    Redirect("onAllocated", nameof(LiveObjects.Add));
    Redirect("onDeallocated", nameof(LiveObjects.Remove));
    module.Write(skiko);

    void Redirect(string from, string to)
    {
        var method = stats.Methods.Single(m => m.Name == from && m.Parameters.Count == 1);
        method.Body = new MethodBody(method);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg, method.Parameters[0]);
        il.Emit(OpCodes.Call, module.ImportReference(typeof(LiveObjects).GetMethod(to)));
        il.Emit(OpCodes.Ret);
    }
}
Console.WriteLine("DotKtX.JetBrains.Skiko.dll counts its native objects now.");
