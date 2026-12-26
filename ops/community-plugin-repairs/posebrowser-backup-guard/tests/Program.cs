using System.Text.Json;
using HS2SandboxPlugin;
string root=Path.GetFullPath(args[0]);if(Directory.Exists(root))throw new InvalidOperationException("New test directory required");Directory.CreateDirectory(root);
var checks=new List<object>();int fails=0;
void Check(string n,bool good){checks.Add(new{name=n,passed=good});if(!good)fails++;}
(string,PoseDataService,PoseGridItem) Sample(string name,bool blocked=false,bool png=false){
 string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);string file=Path.Combine(dir,png?"sample.png":"sample.dat");
 using(var fs=File.Create(file))using(var bw=new BinaryWriter(fs)){if(png)bw.Write(new byte[]{137,80,78,71});bw.Write("【pose】");bw.Write(101);bw.Write(1);bw.Write("Original");bw.Write(new byte[]{1,2,3,4});}
 if(blocked)File.WriteAllText(Path.Combine(dir,"!_AutoBackup"),"blocker");
 return(dir,new PoseDataService(dir),new PoseGridItem{FilePath=file,DisplayName="Original",IsPng=png,DataPosition=png?4:0});
}
{
 var(dir,s,item)=Sample("backup");byte[] original=File.ReadAllBytes(item.FilePath);s.BackupFile(item.FilePath);string backup=Path.Combine(dir,"!_AutoBackup","sample.dat");
 Check("backup_success_exactbytes",File.ReadAllBytes(backup).SequenceEqual(original));
 File.WriteAllBytes(item.FilePath,new byte[]{4,5,6});s.BackupFile(item.FilePath);s.BackupFile(item.FilePath);
 Check("duplicate_keeps_first_backup",File.ReadAllBytes(backup).SequenceEqual(original));
 Check("duplicate_suffix01_exact",File.ReadAllBytes(Path.Combine(dir,"!_AutoBackup","sample-01.dat")).SequenceEqual(new byte[]{4,5,6}));
 Check("duplicate_suffix02",File.Exists(Path.Combine(dir,"!_AutoBackup","sample-02.dat")));
}
{
 var(dir,s,item)=Sample("backup-blocked",true);byte[] before=File.ReadAllBytes(item.FilePath);int w=SandboxServices.Log.Warnings.Count;bool threw=false;
 try{s.BackupFile(item.FilePath);}catch(IOException){threw=true;}
 Check("backup_failure_propagates",threw);Check("backup_failure_warning_retained",SandboxServices.Log.Warnings.Count==w+1);Check("backup_failure_original_unchanged",File.ReadAllBytes(item.FilePath).SequenceEqual(before));
}
{
 var(dir,s,item)=Sample("missing");bool threw=false;try{s.BackupFile(Path.Combine(dir,"missing.dat"));}catch(FileNotFoundException){threw=true;}Check("missing_source_propagates",threw);
}
{
 var(dir,s,item)=Sample("delete-blocked",true);var db=new PoseTagDatabase();byte[] before=File.ReadAllBytes(item.FilePath);int e=SandboxServices.Log.Errors.Count;bool ok=s.DeletePoseFiles(new[]{item},db);
 Check("delete_failure_returnsfalse",!ok);Check("delete_failure_retains_original",File.Exists(item.FilePath)&&File.ReadAllBytes(item.FilePath).SequenceEqual(before));Check("delete_failure_keeps_tags",db.Removed.Count==0);Check("delete_failure_reports_error",SandboxServices.Log.Errors.Count==e+1);
}
{
 var(dir,s,item)=Sample("delete-success");byte[] before=File.ReadAllBytes(item.FilePath);var db=new PoseTagDatabase();bool ok=s.DeletePoseFiles(new[]{item},db);
 Check("delete_success",ok&&!File.Exists(item.FilePath)&&db.Removed.Count==1);Check("delete_success_backup_exact",File.ReadAllBytes(Path.Combine(dir,"!_AutoBackup","sample.dat")).SequenceEqual(before));
}
{
 var(dir,s,item)=Sample("mixed");string failedDir=Path.Combine(dir,"blocked");Directory.CreateDirectory(failedDir);string bad=Path.Combine(failedDir,"bad.dat");File.WriteAllText(bad,"unchanged");Directory.CreateDirectory(Path.Combine(dir,"!_AutoBackup"));File.WriteAllText(Path.Combine(dir,"!_AutoBackup","blocked"),"blocker");var db=new PoseTagDatabase();
 bool ok=s.DeletePoseFiles(new[]{new PoseGridItem{FilePath=bad},item},db);Check("mixedbatch_reportsfalse",!ok);Check("mixedbatch_failed_item_kept",File.Exists(bad)&&File.ReadAllText(bad)=="unchanged");Check("mixedbatch_continues_other_item",!File.Exists(item.FilePath)&&db.Removed.SequenceEqual(new[]{item.FilePath}));
}
foreach(bool blocked in new[]{false,true}){
 var(dir,s,item)=Sample("convert-"+blocked,blocked);string beforePath=item.FilePath;byte[] before=File.ReadAllBytes(beforePath);byte[] png={137,80,78,71};bool ok=s.ConvertDatToPng(item,png);
 if(blocked){Check("convert_failure_returnsfalse",!ok);Check("convert_failure_preservesdata",File.Exists(beforePath)&&File.ReadAllBytes(beforePath).SequenceEqual(before));Check("convert_failure_no_output_or_metadatachange",!File.Exists(Path.ChangeExtension(beforePath,".png"))&&item.FilePath==beforePath&&!item.IsPng&&item.DataPosition==0);}
 else{Check("convert_success",ok&&!File.Exists(beforePath)&&item.IsPng&&item.DataPosition==4);Check("convert_success_content",File.ReadAllBytes(item.FilePath).SequenceEqual(png.Concat(before)));Check("convert_success_backup",File.ReadAllBytes(Path.Combine(dir,"!_AutoBackup","sample.dat")).SequenceEqual(before));}
}
foreach(bool blocked in new[]{false,true}){
 var(dir,s,item)=Sample("rename-"+blocked,blocked);byte[] before=File.ReadAllBytes(item.FilePath);string output=Path.Combine(dir,"renamed.dat");bool ok=s.RebuildPoseDataWithNewName(item,"Renamed",output);
 if(blocked){Check("rename_failure_returnsfalse",!ok);Check("rename_failure_keepsoriginal",File.ReadAllBytes(item.FilePath).SequenceEqual(before));Check("rename_failure_nooutputormetadata",!File.Exists(output)&&item.DisplayName=="Original");}
 else{Check("rename_success_output",ok&&item.FilePath==output&&item.DisplayName=="Renamed");Check("rename_success_backup",File.ReadAllBytes(Path.Combine(dir,"!_AutoBackup","sample.dat")).SequenceEqual(before));using var br=new BinaryReader(File.OpenRead(output));br.ReadString();br.ReadInt32();br.ReadInt32();Check("rename_success_internalname",br.ReadString()=="Renamed");}
}
foreach(bool png in new[]{false,true}){
 var(dir,s,item)=Sample("update-blocked-"+png,true,png);byte[] before=File.ReadAllBytes(item.FilePath);bool ok=s.UpdatePose(item,new Studio.OCIChar(),null);
 Check("update_failure_returnsfalse_"+png,!ok);Check("update_failure_doesnotcall_save_"+png,s.Saves==0);Check("update_failure_preservesoriginal_"+png,File.ReadAllBytes(item.FilePath).SequenceEqual(before));
}
{
 var(dir,s,item)=Sample("update-success");byte[] before=File.ReadAllBytes(item.FilePath);bool ok=s.UpdatePose(item,new Studio.OCIChar(),null);
 Check("update_success_calls_save",ok&&s.Saves==1);Check("update_success_backup",File.ReadAllBytes(Path.Combine(dir,"!_AutoBackup","sample.dat")).SequenceEqual(before));
}
var result=new{passed=checks.Count-fails,failed=fails,checks,scope="Nine actual CIL methods extracted with original EH. Real temp System.IO. Logger/tag database/SavePose/Unity texture/OCI values are explicit synthetic collaborators. No user poses, native rendering, capture coroutine or repair UI execution."};
File.WriteAllText(args[1],JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(new{passed=checks.Count-fails,failed=fails}));return fails==0?0:1;
