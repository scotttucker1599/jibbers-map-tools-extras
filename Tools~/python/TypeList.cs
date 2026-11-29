using System; using System.IO; using System.Linq; using System.Reflection.Metadata; using System.Reflection.PortableExecutable;
// prints: dll \t asmName \t namespace \t name (nested types as Outer/Inner) \t baseTypeName
class P { static void Main(string[] a) {
  using var w = new StreamWriter(a[1]);
  foreach (var f in Directory.GetFiles(a[0], "*.dll")) {
    try {
      using var fs = File.OpenRead(f); using var pe = new PEReader(fs);
      if (!pe.HasMetadata) continue;
      var md = pe.GetMetadataReader(); if (!md.IsAssembly) continue;
      string asm = md.GetString(md.GetAssemblyDefinition().Name);
      foreach (var h in md.TypeDefinitions) {
        var t = md.GetTypeDefinition(h);
        string name = md.GetString(t.Name), ns = md.GetString(t.Namespace);
        var dt = t.GetDeclaringType(); bool nested = !dt.IsNil;
        if (nested) { var d = md.GetTypeDefinition(dt); ns = md.GetString(d.Namespace); name = md.GetString(d.Name) + "/" + name; }
        string bt = "";
        if (!t.BaseType.IsNil) {
          if (t.BaseType.Kind == HandleKind.TypeReference) { var r = md.GetTypeReference((TypeReferenceHandle)t.BaseType); bt = md.GetString(r.Namespace) + "." + md.GetString(r.Name); }
          else if (t.BaseType.Kind == HandleKind.TypeDefinition) { var r = md.GetTypeDefinition((TypeDefinitionHandle)t.BaseType); bt = md.GetString(r.Namespace) + "." + md.GetString(r.Name); }
        }
        w.WriteLine($"{Path.GetFileName(f)}\t{asm}\t{ns}\t{name}\t{bt}");
      }
    } catch (Exception e) { Console.WriteLine(f + ": " + e.Message); }
  }
}}
