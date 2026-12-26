using System;
using System.Collections.Generic;
using System.IO;
namespace BepInEx.Logging{
 public sealed class ManualLogSource{
  public readonly List<string> Warnings=new(),Errors=new();
  public void LogWarning(object x)=>Warnings.Add(x.ToString());
  public void LogError(object x)=>Errors.Add(x.ToString());
 }
}
namespace UnityEngine{
 public class Object{
  public static bool operator !=(Object a,Object b)=>!ReferenceEquals(a,b);
  public static bool operator ==(Object a,Object b)=>ReferenceEquals(a,b);
  public override bool Equals(object o)=>ReferenceEquals(this,o);
  public override int GetHashCode()=>base.GetHashCode();
  public static void Destroy(Object o){}
 }
 public class Texture2D:Object{}
}
namespace Studio{public sealed class OCIChar{}}
namespace HS2SandboxPlugin{
 public static class SandboxServices{public static BepInEx.Logging.ManualLogSource Log{get;}=new();}
 public static class PathEx{public static string Combine(string a,string b,string c)=>throw new NotImplementedException();}
 public sealed class PoseGridItem{
  public string FilePath{get;set;} public string DisplayName{get;set;} public bool IsPng{get;set;} public int DataPosition{get;set;}
  public DateTime LastWriteTime{get;set;}public DateTime CreationTimeUtc{get;set;}public UnityEngine.Texture2D Thumbnail{get;set;}
 }
 public sealed class PoseTagDatabase{public readonly List<string> Removed=new();public void RemoveEntry(PoseGridItem item)=>Removed.Add(item.FilePath);}
 public sealed class PoseDataService{
  public string PoseRootPath{get;}public int Saves;
  public PoseDataService(string root){PoseRootPath=root;}
  public void BackupFile(string filePath)=>throw new NotImplementedException();
  public static string GetRelativePath(string rootPath,string fileDirPath)=>throw new NotImplementedException();
  public static string GetUniqueFilePath(string path)=>throw new NotImplementedException();
  public bool DeletePoseFiles(IEnumerable<PoseGridItem> items,PoseTagDatabase tagDb)=>throw new NotImplementedException();
  public byte[] ReadPoseDataBytes(PoseGridItem item)=>throw new NotImplementedException();
  public bool ConvertDatToPng(PoseGridItem item,byte[] pngBytes)=>throw new NotImplementedException();
  public bool UpdatePose(PoseGridItem item,Studio.OCIChar ociChar,byte[] newPngBytes)=>throw new NotImplementedException();
  public bool RebuildPoseDataWithNewName(PoseGridItem item,string newPoseName,string targetPath)=>throw new NotImplementedException();
  public static byte[] LoadPngBytes(string path)=>new byte[]{137,80,78,71};
  public bool SavePose(string path,string name,byte[] bytes,Studio.OCIChar c){Saves++;File.WriteAllBytes(path,bytes.Concat(new byte[]{9,8,7}).ToArray());return true;}
  public bool SavePoseAsDat(string path,string name,Studio.OCIChar c){Saves++;File.WriteAllBytes(path,new byte[]{9,8,7});return true;}
  public void SyncPoseFileLayoutFromDisk(PoseGridItem item){}
 }
}
