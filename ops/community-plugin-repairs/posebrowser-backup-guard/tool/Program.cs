using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;
const string Original="2447acc863c7e858de85c3504f8db34bb2aedfe48aafbc1c91901be099dd1bca";
string Hash(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
IEnumerable<TypeDefinition> All(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes)foreach(var x in All(n))yield return x;}
string Fingerprint(MethodDefinition m){if(!m.HasBody)return "no-body";var ins=m.Body.Instructions;string Op(object o)=>o switch{Instruction i=>"@"+ins.IndexOf(i),Instruction[] aa=>string.Join(",",aa.Select(i=>"@"+ins.IndexOf(i))),_=>o?.ToString()??""};return string.Join("\n",ins.Select(i=>i.OpCode.Name+":"+Op(i.Operand)))+"\nV="+string.Join(",",m.Body.Variables.Select(v=>v.VariableType.FullName))+"\nEH="+string.Join(";",m.Body.ExceptionHandlers.Select(e=>$"{e.HandlerType}:{ins.IndexOf(e.TryStart)}:{ins.IndexOf(e.TryEnd)}:{ins.IndexOf(e.HandlerStart)}:{ins.IndexOf(e.HandlerEnd)}"));}
string Contract(AssemblyDefinition a){return string.Join("\n",new[]{a.Name.FullName}.Concat(a.MainModule.AssemblyReferences.Select(r=>r.FullName)).Concat(a.MainModule.Types.SelectMany(All).SelectMany(t=>new[]{t.FullName+":"+t.Attributes+":"+t.BaseType?.FullName}.Concat(t.Fields.Select(f=>f.FullName+":"+f.Attributes+":"+(f.HasConstant?f.Constant:""))).Concat(t.Methods.Select(m=>m.FullName+":"+m.Attributes+":"+m.ImplAttributes)).Concat(t.CustomAttributes.Select(x=>x.AttributeType.FullName+":"+string.Join(",",x.ConstructorArguments.Select(c=>c.Value)))))).Concat(a.MainModule.Resources.Select(r=>r.Name+":"+r.Attributes+":"+(r is EmbeddedResource er?Convert.ToHexString(SHA256.HashData(er.GetResourceData())):r.ResourceType.ToString()))));}
void NewOutput(string output,string input){
 output=Path.GetFullPath(output);input=Path.GetFullPath(input);
 if(output.Equals(input,StringComparison.OrdinalIgnoreCase)||File.Exists(output)||Directory.Exists(output)||File.Exists(output+".receipt.json"))throw new InvalidOperationException("A new distinct output is required");
 for(var d=new DirectoryInfo(Path.GetDirectoryName(output)!);d!=null;d=d.Parent){
  if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Reparse output ancestor denied");
  try{if((File.GetAttributes(d.FullName)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Linked output denied");}
  catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  if(new[]{"BepInEx","UserData","mods","abdata"}.Contains(d.Name,StringComparer.OrdinalIgnoreCase)||d.Name.EndsWith("_Data",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Runtime/content output denied");
  if(File.Exists(Path.Combine(d.FullName,".git"))||Directory.Exists(Path.Combine(d.FullName,".git")))throw new InvalidOperationException("Repository output denied");
  if(File.Exists(Path.Combine(d.FullName,"CharaStudio.exe"))&&Path.GetRelativePath(d.FullName,output).Split(Path.DirectorySeparatorChar)[0]!=".scratch")throw new InvalidOperationException("Game output must be private scratch");
 }
}
void Write(AssemblyDefinition a,string p){using var buffer=new MemoryStream();a.Write(buffer);Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p))!);using var s=new FileStream(p,FileMode.CreateNew);buffer.Position=0;buffer.CopyTo(s);}
if(args.Length!=4||!new[]{"patch","extract"}.Contains(args[0]))throw new ArgumentException("patch original game-root new-output | extract reviewed-input fixture new-output");
string mode=args[0],input=args[1],fixture=args[2],output=args[3];NewOutput(output,input);string hash=Hash(input);
if(mode=="patch"&&hash!=Original)throw new InvalidOperationException("Unsupported original SHA256");
using var a=AssemblyDefinition.ReadAssembly(input);var t=a.MainModule.GetType("HS2SandboxPlugin.PoseDataService");var backup=t.Methods.Single(m=>m.Name=="BackupFile");
if(mode=="patch"){
 var methods=a.MainModule.Types.SelectMany(All).SelectMany(x=>x.Methods).ToArray();var before=methods.ToDictionary(m=>m.FullName,Fingerprint);var contract=Contract(a);
 if(backup.Body.ExceptionHandlers.Count!=1)throw new InvalidOperationException("Unknown backup EH shape");
 var eh=backup.Body.ExceptionHandlers[0];var end=eh.HandlerEnd.Previous;
 if(eh.HandlerType!=ExceptionHandlerType.Catch||eh.CatchType.FullName!="System.Exception"||end.Offset!=0x75||end.OpCode!=OpCodes.Leave_S||!ReferenceEquals(end.Operand,eh.HandlerEnd)||end.Previous.OpCode!=OpCodes.Callvirt||((MethodReference)end.Previous.Operand).FullName!="System.Void BepInEx.Logging.ManualLogSource::LogWarning(System.Object)")throw new InvalidOperationException("Unknown exact backup catch tail");
 end.OpCode=OpCodes.Rethrow;end.Operand=null;
 var changed=methods.Where(m=>before[m.FullName]!=Fingerprint(m)).Select(m=>m.FullName).ToArray();
 if(changed.Length!=1||changed[0]!=backup.FullName||Contract(a)!=contract)throw new InvalidOperationException("Unexpected method or metadata mutation");
 Write(a,output);using var readback=AssemblyDefinition.ReadAssembly(output);var rb=readback.MainModule.GetType(t.FullName).Methods.Single(m=>m.Name=="BackupFile");
 if(rb.Body.ExceptionHandlers.Single().HandlerEnd.Previous.OpCode!=OpCodes.Rethrow)throw new InvalidOperationException("Readback not rethrow");
 var receipt=new{originalSha256=hash,outputSha256=Hash(output),changed,totalMethods=methods.Length,unchangedMethods=methods.Length-1,metadataUnchanged=true,scope="Only exact BackupFile catch tail leave.s becomes rethrow after original LogWarning. No installation or game run."};File.WriteAllText(output+".receipt.json",JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(receipt));return;
}
if(hash!=Original){using var receipt=JsonDocument.Parse(File.ReadAllText(input+".receipt.json"));if(receipt.RootElement.GetProperty("originalSha256").GetString()!=Original||receipt.RootElement.GetProperty("outputSha256").GetString()!=hash)throw new InvalidOperationException("Unreviewed candidate");}
using var f=AssemblyDefinition.ReadAssembly(fixture);var dest=f.MainModule.GetType(t.FullName);
var names=new[]{"BackupFile","GetRelativePath","GetUniqueFilePath","DeletePoseFiles","ReadPoseDataBytes","ConvertDatToPng","UpdatePose","RebuildPoseDataWithNewName"};
foreach(var name in names){var source=t.Methods.Single(m=>m.Name==name);Clone.Body(source,dest.Methods.Single(m=>m.Name==name),f.MainModule);}
var ps=a.MainModule.GetType("HS2SandboxPlugin.PathEx").Methods.Single(m=>m.Name=="Combine");Clone.Body(ps,f.MainModule.GetType("HS2SandboxPlugin.PathEx").Methods.Single(m=>m.Name=="Combine"),f.MainModule);
Write(f,output);Console.WriteLine(JsonSerializer.Serialize(new{inputSha256=hash,actualCilMethods=9,scope="Fullmethod CIL/EH cloned unchanged; realSystem.IO, synthetic logger/tagDB/save/Unity dependencies. No targetassembly execution."}));
