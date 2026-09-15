using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

public class SetupChecks {
 static int checks;
 static void Check(bool value,string label) { if(!value) throw new Exception(label); checks++; Console.WriteLine("PASS "+label); }
 static void MustFail(Action action,string label) { bool failed=false; try { action(); } catch { failed=true; } Check(failed,label); }
 public static int Main() {
  string keyPath="Software\\DualLink\\SelfTest-"+Guid.NewGuid().ToString("N");
  string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"setup-checks-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
  try {
   using(var key=Registry.CurrentUser.CreateSubKey(keyPath)) {
    key.SetValue("HttpProxy","old.example",RegistryValueKind.String);
    key.SetValue("HttpPort",8080,RegistryValueKind.DWord);
    key.SetValue("HttpsProxy","%ORIGINAL_TEST_VALUE%",RegistryValueKind.ExpandString);
    key.SetValue("nProxyMode",new byte[]{3,4},RegistryValueKind.Binary);
    key.SetValue("ExceptionProxyServers",new string[]{"a","b"},RegistryValueKind.MultiString);
    key.SetValue("KeepOtherSetting",42,RegistryValueKind.DWord);
    string backup=Path.Combine(root,"idm.xml");
    PcSetup.ChangeIdm(key,backup,false);
    Check(PcSetup.IdmReady(key),"IDM setup writes the correct proxy, string ports, mode and connection count");
    byte[] first=File.ReadAllBytes(backup);
    PcSetup.ChangeIdm(key,backup,false);
    Check(first.SequenceEqual(File.ReadAllBytes(backup)),"Repeated IDM setup preserves the original backup");
    key.SetValue("HttpProxy","manually-edited.example");
    MustFail(()=>PcSetup.ChangeIdm(key,backup,true),"IDM restore refuses to overwrite later manual edits");
    Check((string)key.GetValue("HttpProxy")=="manually-edited.example" && File.Exists(backup),"IDM restore conflict keeps edits and backup");
    key.SetValue("HttpProxy","127.0.0.1");
    PcSetup.ChangeIdm(key,backup,true);
    Check((string)key.GetValue("HttpProxy")=="old.example" && (int)key.GetValue("HttpPort")==8080 && key.GetValueKind("HttpPort")==RegistryValueKind.DWord,"IDM restore preserves original values and registry types");
    Check((string)key.GetValue("HttpsProxy",null,RegistryValueOptions.DoNotExpandEnvironmentNames)=="%ORIGINAL_TEST_VALUE%" && key.GetValueKind("HttpsProxy")==RegistryValueKind.ExpandString,"IDM restore preserves unexpanded strings");
    Check(((byte[])key.GetValue("nProxyMode")).SequenceEqual(new byte[]{3,4}) && ((string[])key.GetValue("ExceptionProxyServers")).SequenceEqual(new[]{"a","b"}),"IDM backup round-trips binary and array values");
    Check(key.GetValue("UseHttpsProxy")==null && key.GetValue("MaxConnectionsNumber")==null,"IDM restore removes values that did not originally exist");
    Check((int)key.GetValue("KeepOtherSetting")==42 && !File.Exists(backup),"IDM leaves unrelated settings alone and retires restored backup");
    Check(PcSetup.ChangeIdm(key,backup,true).Contains("no saved"),"IDM restore without a backup makes no change");
    File.WriteAllText(backup,"invalid backup");
    MustFail(()=>PcSetup.ChangeIdm(key,backup,false),"Invalid IDM backup blocks setup before changing settings");
    Check((string)key.GetValue("HttpProxy")=="old.example","IDM stays unchanged after backup validation failure");
   }
   string steam=Path.Combine(root,"Steam"); string config=PcSetup.SteamConfig(steam); string steamBackup=PcSetup.SteamBackup(steam);
   byte[] original=Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("\"proxyconfig\"\n{\n \"proxy_mode\" \"0\"\n // preserve this original file exactly\n}\n")).ToArray();
   PcSetup.AtomicWrite(config,original);
   PcSetup.ChangeSteam(steam,false);
   Check(PcSetup.SteamReady(steam),"Steam setup writes the tested native proxy settings");
   byte[] originalBackup=File.ReadAllBytes(steamBackup);
   PcSetup.ChangeSteam(steam,false);
   Check(originalBackup.SequenceEqual(File.ReadAllBytes(steamBackup)),"Repeated Steam setup preserves the original backup");
   PcSetup.AtomicWrite(config,Encoding.UTF8.GetBytes("\"proxyconfig\"{\"port\" \"17891\" \"address\" \"http://127.0.0.1\" \"exclude_local\" \"1\" \"proxy_mode\" \"2\"}"));
   Check(PcSetup.SteamReady(steam),"Steam accepts equivalent native field order and whitespace");
   PcSetup.ChangeSteam(steam,true);
   Check(original.SequenceEqual(File.ReadAllBytes(config)) && !File.Exists(steamBackup),"Steam restore reproduces the exact original encoding, comments and bytes");
   PcSetup.ChangeSteam(steam,false);
   byte[] edit=Encoding.UTF8.GetBytes(PcSetup.SteamSettings.Replace("17891","9000")); File.WriteAllBytes(config,edit);
   MustFail(()=>PcSetup.ChangeSteam(steam,true),"Steam restore refuses to overwrite later manual edits");
   Check(File.ReadAllBytes(config).SequenceEqual(edit) && File.Exists(steamBackup),"Steam restore conflict preserves the edited file and backup");
   File.WriteAllText(config,PcSetup.SteamSettings); PcSetup.ChangeSteam(steam,true);
   File.Delete(config);
   PcSetup.ChangeSteam(steam,false); Check(PcSetup.SteamReady(steam),"Steam setup creates a missing config folder/file");
   PcSetup.ChangeSteam(steam,true); Check(!File.Exists(config),"Steam restore removes a config file that did not originally exist");
   Check(PcSetup.ChangeSteam(steam,true).Contains("no saved"),"Steam restore without a backup makes no change");
   PcSetup.Save(steamBackup,new SavedSteamFile{Exists=true,Data=null});
   MustFail(()=>PcSetup.ChangeSteam(steam,false),"Invalid Steam backup blocks setup without creating config");
   Check(!File.Exists(config),"Steam stays unchanged after backup validation failure");
   File.Delete(steamBackup);
   Directory.CreateDirectory(config);
   MustFail(()=>PcSetup.ChangeSteam(steam,false),"Steam reports file-write failure instead of claiming success");
   Check(File.Exists(steamBackup),"Steam retains the original backup when a write fails");
   Check(!Directory.GetFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"Atomic writes leave no incomplete temporary files");
   MustFail(()=>PcSetup.RequireClosed(System.Diagnostics.Process.GetCurrentProcess().ProcessName),"Running-app check blocks setup before changing configuration");
   Console.WriteLine("Passed "+checks+" checks. Only a temporary registry key and scratch files were modified.");
   return 0;
  } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
  finally { Registry.CurrentUser.DeleteSubKeyTree(keyPath,false); }
 }
}
