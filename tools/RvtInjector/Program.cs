using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RvtInjector
{
    /// <summary>
    /// Добавляет в <Module>..cctor целевой сборки вызов [RvtLoader]RvtLoader.Entry::Init().
    /// Всегда патчит свежую копию из бэкапа, поэтому повторный запуск безопасен.
    /// Использование:
    ///   RvtInjector inject &lt;target.dll&gt; &lt;backup.orig&gt;
    ///   RvtInjector restore &lt;target.dll&gt; &lt;backup.orig&gt;
    ///   RvtInjector verify &lt;target.dll&gt;
    /// </summary>
    internal static class Program
    {
        private const string LoaderAssembly = "RvtLoader";
        private const string LoaderNamespace = "RvtLoader";
        private const string LoaderType = "Entry";
        private const string LoaderMethod = "Init";

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length < 1)
                {
                    Console.WriteLine("Usage: RvtInjector inject|restore <target.dll> <backup.orig>");
                    Console.WriteLine("       RvtInjector verify <target.dll>");
                    return 2;
                }

                string cmd = args[0].ToLowerInvariant();
                if (cmd == "inject")
                {
                    if (args.Length < 3) { Console.Error.WriteLine("inject needs <target.dll> <backup.orig>"); return 2; }
                    string target = Path.GetFullPath(args[1]);
                    string backup = Path.GetFullPath(args[2]);
                    Inject(target, backup);
                    return 0;
                }
                if (cmd == "restore")
                {
                    if (args.Length < 3) { Console.Error.WriteLine("restore needs <target.dll> <backup.orig>"); return 2; }
                    string target = Path.GetFullPath(args[1]);
                    string backup = Path.GetFullPath(args[2]);
                    if (!File.Exists(backup)) { Console.Error.WriteLine("Backup not found: " + backup); return 1; }
                    File.Copy(backup, target, true);
                    Console.WriteLine("Restored " + target + " from " + backup);
                    return 0;
                }
                if (cmd == "verify")
                {
                    if (args.Length < 2) { Console.Error.WriteLine("verify needs <target.dll>"); return 2; }
                    string target = Path.GetFullPath(args[1]);
                    var ok = HasInitCall(AssemblyDefinition.ReadAssembly(target));
                    Console.WriteLine("Has injected call: " + ok);
                    return ok ? 0 : 1;
                }

                Console.Error.WriteLine("Unknown command: " + cmd);
                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex);
                return 1;
            }
        }

        private static void Inject(string target, string backup)
        {
            string targetDir = Path.GetDirectoryName(target);
            if (!File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.Copy(target, backup, true);
                Console.WriteLine("Backup created: " + backup);
            }

            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(targetDir);

            using (var asm = AssemblyDefinition.ReadAssembly(backup, new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadingMode = ReadingMode.Immediate,
                InMemory = true,
                ReadSymbols = false
            }))
            {
                ModuleDefinition mod = asm.MainModule;
                TypeDefinition moduleType = mod.Types.FirstOrDefault(t => t.Name == "<Module>");
                if (moduleType == null)
                {
                    moduleType = new TypeDefinition("", "<Module>", TypeAttributes.NotPublic);
                    mod.Types.Add(moduleType);
                }

                if (moduleType.Methods.Any(m => m.Name == ".cctor"))
                {
                    throw new InvalidOperationException("Module already has .cctor in " + backup + "; refusing to patch twice.");
                }

                var cctor = new MethodDefinition(
                    ".cctor",
                    MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig |
                    MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
                    mod.TypeSystem.Void);

                var loaderAsmRef = new AssemblyNameReference(LoaderAssembly, new Version(1, 0, 0, 0));
                mod.AssemblyReferences.Add(loaderAsmRef);

                var loaderTypeRef = new TypeReference(LoaderNamespace, LoaderType, mod, loaderAsmRef);
                var initRef = new MethodReference(LoaderMethod, mod.TypeSystem.Void, loaderTypeRef)
                {
                    HasThis = false,
                    CallingConvention = MethodCallingConvention.Default
                };

                ILProcessor il = cctor.Body.GetILProcessor();
                il.Emit(OpCodes.Call, initRef);
                il.Emit(OpCodes.Ret);

                moduleType.Methods.Add(cctor);

                string staged = target + ".new";
                asm.Write(staged, new WriterParameters { WriteSymbols = false });

                // Проверяем, что записанная сборка читается и содержит вызов.
                using (var check = AssemblyDefinition.ReadAssembly(staged))
                {
                    if (!HasInitCall(check))
                        throw new InvalidOperationException("Verification failed: injected call not found in staged assembly.");
                }

                File.Copy(staged, target, true);
                File.Delete(staged);
                Console.WriteLine("Injected module initializer into " + target);
            }
        }

        private static bool HasInitCall(AssemblyDefinition asm)
        {
            ModuleDefinition mod = asm.MainModule;
            TypeDefinition moduleType = mod.Types.FirstOrDefault(t => t.Name == "<Module>");
            if (moduleType == null) return false;
            MethodDefinition cctor = moduleType.Methods.FirstOrDefault(m => m.Name == ".cctor");
            if (cctor == null || !cctor.HasBody) return false;
            foreach (Instruction instr in cctor.Body.Instructions)
            {
                if (instr.OpCode == OpCodes.Call && instr.Operand is MethodReference mr &&
                    mr.DeclaringType != null &&
                    mr.DeclaringType.Scope is AssemblyNameReference anr &&
                    anr.Name == LoaderAssembly &&
                    mr.DeclaringType.Name == LoaderType &&
                    mr.Name == LoaderMethod)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
