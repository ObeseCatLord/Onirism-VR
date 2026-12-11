using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Text;
// usage: ildump <asm> <outdir>   -> writes one .il.txt per top-level type (namespace path) + index.txt
var asmPath = args[0]; var outDir = args[1];
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(asmPath));
var asm = AssemblyDefinition.ReadAssembly(asmPath, new ReaderParameters { AssemblyResolver = resolver });
Directory.CreateDirectory(outDir);
var index = new StringBuilder();
foreach (var t in asm.MainModule.Types)
{
    if (t.Name == "<Module>") continue;
    var sb = new StringBuilder();
    DumpType(t, sb, "");
    var fname = (t.FullName).Replace('/', '+').Replace('<','_').Replace('>','_').Replace('`','_');
    File.WriteAllText(Path.Combine(outDir, fname + ".txt"), sb.ToString());
    index.AppendLine($"{t.FullName} : {t.BaseType?.FullName}  [{t.Methods.Count}m {t.Fields.Count}f]");
}
File.WriteAllText(Path.Combine(outDir, "_index.txt"), index.ToString());

static void DumpType(TypeDefinition t, StringBuilder sb, string ind)
{
    sb.AppendLine($"{ind}{(t.IsEnum?"enum":t.IsInterface?"interface":t.IsValueType?"struct":"class")} {t.FullName} : {t.BaseType?.FullName} {string.Join(", ", t.Interfaces.Select(i=>i.InterfaceType.Name))}");
    if (t.IsEnum) { foreach (var f in t.Fields.Where(f=>f.IsStatic)) sb.AppendLine($"{ind}  {f.Name} = {f.Constant}"); return; }
    foreach (var f in t.Fields) sb.AppendLine($"{ind}  field {(f.IsStatic?"static ":"")}{(f.IsPublic?"public ":"")}{f.FieldType.FullName} {f.Name}");
    foreach (var p in t.Properties) sb.AppendLine($"{ind}  prop {p.PropertyType.FullName} {p.Name}");
    foreach (var m in t.Methods)
    {
        sb.AppendLine($"{ind}  method {(m.IsStatic?"static ":"")}{(m.IsVirtual?"virtual ":"")}{m.ReturnType.FullName} {m.Name}({string.Join(", ", m.Parameters.Select(p=>p.ParameterType.Name+" "+p.Name))})");
        if (!m.HasBody) continue;
        foreach (var ins in m.Body.Instructions)
        {
            string op = ins.Operand switch {
                null => "",
                Instruction i => $"IL_{i.Offset:x4}",
                Instruction[] arr => string.Join(",", arr.Select(i=>$"IL_{i.Offset:x4}")),
                MethodReference mr => $"{mr.DeclaringType.Name}::{mr.Name}{(mr is GenericInstanceMethod gim ? "<" + string.Join(",", gim.GenericArguments.Select(a=>a.Name)) + ">" : "")}({string.Join(",", mr.Parameters.Select(p=>p.ParameterType.Name))})",
                FieldReference fr => $"{fr.DeclaringType.Name}::{fr.Name}",
                TypeReference tr => tr.FullName,
                string s => "\"" + s.Replace("\n","\\n") + "\"",
                VariableDefinition v => $"V{v.Index}",
                ParameterDefinition pd => pd.Name,
                _ => ins.Operand.ToString()
            };
            sb.AppendLine($"{ind}    IL_{ins.Offset:x4} {ins.OpCode.Name} {op}");
        }
    }
    foreach (var n in t.NestedTypes) DumpType(n, sb, ind + "  ");
}
