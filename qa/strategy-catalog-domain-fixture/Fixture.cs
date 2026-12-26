using ZapretManager.Services;
using ZapretManager.Models;
using System.Security.Cryptography;
using System.Text;
static class Fixture
{
 public static void Run(string root)
 {
  var sourcePath=Path.GetFullPath(root);
  var fullPath=Path.Combine(Path.GetTempPath(),"noir-catalog-fixture-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(fullPath);
  try {
  foreach(var dir in Directory.EnumerateDirectories(sourcePath,"*",SearchOption.AllDirectories))
  {
   if(File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Fixture includes a redirected path");
   Directory.CreateDirectory(Path.Combine(fullPath,Path.GetRelativePath(sourcePath,dir)));
  }
  foreach(var file in Directory.EnumerateFiles(sourcePath,"*",SearchOption.AllDirectories))
  {
   if(File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Fixture includes a redirected path");
   File.Copy(file,Path.Combine(fullPath,Path.GetRelativePath(sourcePath,file)));
  }
  ZapretInstallation Load()=>new(){RootPath=fullPath,BinPath=Path.Combine(fullPath,"bin"),ListsPath=Path.Combine(fullPath,"lists"),UtilsPath=Path.Combine(fullPath,"utils"),ServiceBatPath=Path.Combine(fullPath,"service.bat"),Version="2.0.0",Engine=new(Path.Combine(fullPath,"bin","winws2.exe"),Path.Combine(fullPath,"lua"),true,true),Profiles=Directory.EnumerateFiles(fullPath,"*.bat").Where(p=>Path.GetFileName(p).StartsWith("general",StringComparison.OrdinalIgnoreCase)||KinqSplitProfileBuilder.IsGenerated(Path.GetFileName(p))).Select(p=>new ConfigProfile(Path.GetFileName(p),p)).ToArray()};
  var install=Load();
  if(install.Profiles.Count!=24)throw new ArgumentException("Fresh 24-profile test fixture required.");
  KinqSplitProfileBuilder.VerifyEngine(install);
  var initial=Directory.EnumerateFiles(fullPath,"*",SearchOption.AllDirectories).ToDictionary(p=>p,p=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
  KinqSplitProfileBuilder.InstallDefaultPack(install);
  install=Load();
  var outputs=new List<KinqSplitOutput>();
  foreach(var source in install.Profiles.Where(p=>KinqSplitVerifiedRelease.Profiles.ContainsKey(p.FileName)))
   foreach(var scope in new[]{"youtube","discord"})
    foreach(var tcp in new[]{true,false})
    {
      var sorted=KinqStrategyCatalog.Scope(new(source.FileName,scope,tcp));
      var output=KinqSplitProfileBuilder.Build(source,sorted,KinqSplitProfileBuilder.DefaultExclude,tcp);
      if(tcp&&Encoding.UTF8.GetString(output.Batch).Contains("--wf-udp-out"))throw new Exception("TCP unexpectedly uses UDP");
      if(!Encoding.UTF8.GetString(output.AllowBytes).Contains(scope+".com"))throw new Exception("wrong scope");
      outputs.Add(output);
    }
  if(outputs.Select(x=>x.ProfileId).Distinct().Count()!=96)throw new Exception("Duplicate IDs");
  var seen=outputs.Select(x=>Encoding.UTF8.GetString(x.Batch).Split("start \"zapret:")[1].Replace(Path.GetFileNameWithoutExtension(x.ProfileId),"PROFILE")+"\n"+Encoding.UTF8.GetString(x.AllowBytes)).Distinct().Count();
  if(seen!=96)throw new Exception("Duplicate actual generated content");
  foreach(var chunk in outputs.Chunk(32)) {
    KinqSplitProfileBuilder.InstallPack(install,new(chunk,Array.Empty<string>(),0));
    install=Load();
  }
  foreach(var output in outputs)KinqSplitProfileBuilder.ValidateGeneratedForUse(install,install.Profiles.Single(p=>p.FileName==output.ProfileId));
  foreach(var (path,hash) in initial)if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))!=hash)throw new Exception("Changed original "+path);
  Console.WriteLine($"Windows typed scope fixture: 96/96 unique locally rendered + validated; {initial.Count} old files byte-identical; final {install.Profiles.Count} profiles. No BAT run.");
  } finally { Directory.Delete(fullPath,true); }
 }
}
