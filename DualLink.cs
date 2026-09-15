using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Xml.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public class SavedSetting {
 public string Name; public bool Exists; public RegistryValueKind Kind;
 [XmlElement("Text",typeof(string)), XmlElement("Number",typeof(int)), XmlElement("LargeNumber",typeof(long)), XmlElement("Bytes",typeof(byte[])), XmlElement("Strings",typeof(string[]))]
 public object Value;
}
public class SavedSteamFile { public bool Exists; public byte[] Data; }

// Setup changes only these app settings. Backups stay on the receiving PC, never beside the portable EXE.
public static class PcSetup {
 public const string IdmKey="Software\\DownloadManager";
 public static readonly string IdmBackup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualLink","idm-before-setup.xml");
 public const string SteamSettings="\"proxyconfig\"\r\n{\r\n\t\"proxy_mode\"\t\t\"2\"\r\n\t\"address\"\t\t\"http://127.0.0.1\"\r\n\t\"port\"\t\t\"17891\"\r\n\t\"exclude_local\"\t\t\"1\"\r\n}\r\n";
 public static readonly Dictionary<string,object> IdmSettings=new Dictionary<string,object> {
  {"HttpProxy","127.0.0.1"},{"HttpPort","17891"},{"HttpsProxy","127.0.0.1"},{"HttpsPort","17891"},
  {"UseHttpProxy",1},{"UseHttpsProxy",1},{"UseFtpProxy",0},{"bUseSocks",0},{"nProxyMode",16},
  {"ExceptionProxyServers",""},{"MaxConnectionsNumber",32}
 };
 static string RegistryText(RegistryKey root,string path,string name) {
  using(var key=root.OpenSubKey(path)) return key==null?null:key.GetValue(name) as string;
 }
 static string ExistingExe(IEnumerable<string> paths) {
  foreach(var path in paths) if(!string.IsNullOrWhiteSpace(path)) {
   var p=Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
   if(File.Exists(p)) return Path.GetFullPath(p);
  }
  return null;
 }
 public static string FindIdm() {
  return ExistingExe(new[]{RegistryText(Registry.CurrentUser,IdmKey,"ExePath"),
   RegistryText(Registry.LocalMachine,"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\IDMan.exe",""),
   RegistryText(Registry.LocalMachine,"SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Internet Download Manager","DisplayIcon"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Internet Download Manager","IDMan.exe"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Internet Download Manager","IDMan.exe")});
 }
 public static string FindSteam() {
  var paths=new[]{RegistryText(Registry.CurrentUser,"Software\\Valve\\Steam","SteamExe"),
   SteamExe(RegistryText(Registry.CurrentUser,"Software\\Valve\\Steam","SteamPath")),
   SteamExe(RegistryText(Registry.LocalMachine,"SOFTWARE\\WOW6432Node\\Valve\\Steam","InstallPath")),
   SteamExe(RegistryText(Registry.LocalMachine,"SOFTWARE\\Valve\\Steam","InstallPath")),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam","steam.exe")};
  var exe=ExistingExe(paths); return exe==null?null:Path.GetDirectoryName(exe);
 }
 static string SteamExe(string directory) { return string.IsNullOrWhiteSpace(directory)?null:Path.Combine(directory,"steam.exe"); }
 public static bool Running(string name) {
  var processes=Process.GetProcessesByName(name); bool found=processes.Length>0;
  foreach(var process in processes) process.Dispose(); return found;
 }
 public static void RequireClosed(string name) {
  if(Running(name)) throw new IOException("Exit "+(name=="IDMan"?"IDM (including its icon near the Windows clock)":"Steam")+" first, then try again. Your downloads have not been stopped.");
 }
 public static string SteamConfig(string directory) { return Path.Combine(directory,"config","proxyconfig.vdf"); }
 public static string SteamBackup(string directory) { return Path.Combine(directory,"config","proxyconfig.duallink-backup.xml"); }
 public static void AtomicWrite(string path,byte[] bytes) {
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
  string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try {
   using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { stream.Write(bytes,0,bytes.Length); stream.Flush(true); }
   if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
  } finally { if(File.Exists(temp)) File.Delete(temp); }
 }
 public static void Save<T>(string path,T data) {
  using(var stream=new MemoryStream()) { new XmlSerializer(typeof(T)).Serialize(stream,data); AtomicWrite(path,stream.ToArray()); }
 }
 public static T Load<T>(string path) {
  var settings=new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null};
  using(var reader=System.Xml.XmlReader.Create(path,settings)) return (T)new XmlSerializer(typeof(T)).Deserialize(reader);
 }
 static SavedSetting[] Snapshot(RegistryKey key) {
  return IdmSettings.Keys.Select(name=>{
   bool exists=key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase);
   return new SavedSetting{Name=name,Exists=exists,Kind=exists?key.GetValueKind(name):RegistryValueKind.String,
    Value=exists?key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames):null};
  }).ToArray();
 }
 static SavedSetting[] ReadIdmBackup(string path) {
  var saved=Load<SavedSetting[]>(path);
  if(saved==null || saved.Length!=IdmSettings.Count || saved.Any(x=>x==null || !IdmSettings.ContainsKey(x.Name)) || saved.Select(x=>x.Name).Distinct().Count()!=saved.Length)
   throw new IOException("The IDM settings backup is invalid. No settings were changed.");
  return saved;
 }
 static void PutBack(RegistryKey key,SavedSetting[] saved) {
  foreach(var item in saved) if(item.Exists) key.SetValue(item.Name,item.Value,item.Kind); else key.DeleteValue(item.Name,false);
  key.Flush();
 }
 public static bool IdmReady(RegistryKey key) {
  return key!=null && IdmSettings.All(pair=>object.Equals(key.GetValue(pair.Key,null,RegistryValueOptions.DoNotExpandEnvironmentNames),pair.Value)
   && key.GetValueKind(pair.Key)==(pair.Value is int?RegistryValueKind.DWord:RegistryValueKind.String));
 }
 public static bool IdmReady() { using(var key=Registry.CurrentUser.OpenSubKey(IdmKey)) return IdmReady(key); }
 // The test harness passes an isolated registry key and directory to exercise the actual setup/restore code.
 public static string ChangeIdm(RegistryKey key,string backup,bool restore) {
  if(restore && !File.Exists(backup)) return "IDM: no saved settings to restore.";
  var before=Snapshot(key);
  if(!restore && IdmReady(key)) return "IDM: already using DualLink.";
  SavedSetting[] saved=null;
  if(File.Exists(backup)) saved=ReadIdmBackup(backup);
  if(restore) {
   // Keep later manual edits: only revert values that still match our setup or the original backup.
   foreach(var item in before) {
    var original=saved.Single(x=>x.Name==item.Name);
    bool unchanged=item.Exists && object.Equals(item.Value,IdmSettings[item.Name]) && item.Kind==(IdmSettings[item.Name] is int?RegistryValueKind.DWord:RegistryValueKind.String);
    bool originalValue=item.Exists==original.Exists && (!item.Exists || (item.Kind==original.Kind && EqualValue(item.Value,original.Value)));
    if(!unchanged && !originalValue) throw new IOException("IDM settings were edited after setup. Restore was stopped to preserve those edits. Your backup is at "+backup);
   }
  } else if(saved==null) Save(backup,before);
  try {
   if(restore) PutBack(key,saved);
   else { foreach(var pair in IdmSettings) key.SetValue(pair.Key,pair.Value,pair.Value is int?RegistryValueKind.DWord:RegistryValueKind.String); key.Flush(); if(!IdmReady(key)) throw new IOException("IDM settings could not be verified."); }
  } catch(Exception error) {
   try { PutBack(key,before); } catch(Exception rollback) { throw new IOException(error.Message+" Previous settings could not be put back: "+rollback.Message+". Backup: "+backup,error); }
   throw;
  }
  if(restore) File.Delete(backup);
  return restore?"IDM: previous settings restored.":"IDM: setup complete. Open IDM to use DualLink.";
 }
 static bool EqualValue(object a,object b) {
  if(a is byte[] && b is byte[]) return ((byte[])a).SequenceEqual((byte[])b);
  if(a is string[] && b is string[]) return ((string[])a).SequenceEqual((string[])b);
  return object.Equals(a,b);
 }
 public static bool SteamReady(string directory) {
  string path=SteamConfig(directory); return File.Exists(path) && IsSteamSettings(File.ReadAllBytes(path));
 }
 static bool IsSteamSettings(byte[] bytes) {
  string value; using(var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true)) value=reader.ReadToEnd();
  // Compare quoted tokens, allowing Steam to reorder fields or reformat whitespace, but not unknown settings.
  var match=Regex.Match(value,"^\\s*\"proxyconfig\"\\s*\\{(?<body>[^{}]*)\\}\\s*$"); if(!match.Success) return false;
  string body=match.Groups["body"].Value; const string pair="\"(?<key>[^\"\\\\]*)\"\\s*\"(?<value>[^\"\\\\]*)\"";
  if(!string.IsNullOrWhiteSpace(Regex.Replace(body,pair,""))) return false;
  var pairs=Regex.Matches(body,pair).Cast<Match>().ToArray();
  var expected=new Dictionary<string,string>{{"proxy_mode","2"},{"address","http://127.0.0.1"},{"port","17891"},{"exclude_local","1"}};
  return pairs.Length==4 && pairs.Select(p=>p.Groups["key"].Value).Distinct().Count()==4 && pairs.All(p=>expected.ContainsKey(p.Groups["key"].Value) && expected[p.Groups["key"].Value]==p.Groups["value"].Value);
 }
 public static string ChangeSteam(string directory,bool restore) {
  string config=SteamConfig(directory),backup=SteamBackup(directory);
  var before=new SavedSteamFile{Exists=File.Exists(config)}; if(before.Exists) before.Data=File.ReadAllBytes(config);
  if(restore && !File.Exists(backup)) return "Steam: no saved settings to restore.";
  if(!restore && before.Exists && IsSteamSettings(before.Data)) return "Steam: already using DualLink.";
  SavedSteamFile saved=null; if(File.Exists(backup)) {
   saved=Load<SavedSteamFile>(backup);
   if(saved==null || (saved.Exists && saved.Data==null)) throw new IOException("The Steam backup is invalid. No settings were changed.");
  }
  if(restore) {
   bool original=before.Exists==saved.Exists && (!before.Exists || before.Data.SequenceEqual(saved.Data));
   if(!original && (!before.Exists || !IsSteamSettings(before.Data))) throw new IOException("Steam proxy settings were edited after setup. Restore was stopped to preserve those edits. Your backup is at "+backup);
   if(saved.Exists) AtomicWrite(config,saved.Data); else if(before.Exists) File.Delete(config);
   File.Delete(backup);
  } else {
   if(saved==null) Save(backup,before);
   AtomicWrite(config,Encoding.UTF8.GetBytes(SteamSettings));
   if(!SteamReady(directory)) throw new IOException("Steam settings could not be verified. Previous settings are saved at "+backup);
  }
  return restore?"Steam: previous settings restored.":"Steam: setup complete. Open Steam to use DualLink.";
 }
 public static string ConfigureIdm(bool restore) {
  if(!restore && IdmReady()) return "IDM: already using DualLink.";
  RequireClosed("IDMan");
  using(var key=Registry.CurrentUser.CreateSubKey(IdmKey)) return ChangeIdm(key,IdmBackup,restore);
 }
 public static async Task<string> ConfigureSteam(string directory,bool restore) {
  if(!restore && SteamReady(directory)) return "Steam: already using DualLink.";
  RequireClosed("steam");
  try { return ChangeSteam(directory,restore); }
  catch(UnauthorizedAccessException) { }
  // Elevate only the Steam file operation. IDM always uses the original user's HKCU, even with different UAC credentials.
  var start=new ProcessStartInfo(Application.ExecutablePath,(restore?"--restore-steam ":"--setup-steam ")+"\""+directory+"\"") { UseShellExecute=true,Verb="runas" };
  using(var process=Process.Start(start)) {
   await Task.Run(()=>process.WaitForExit());
   if(process.ExitCode!=0) throw new IOException("Steam setup did not finish. If Windows declined permission, allow the administrator request and try again.");
  }
  return restore?"Steam: previous settings restored.":"Steam: setup complete. Open Steam to use DualLink.";
 }
 public static int SteamHelper(string directory,bool restore) {
  try {
   string full=Path.GetFullPath(directory);
   if(!File.Exists(Path.Combine(full,"steam.exe"))) throw new IOException("Steam was not found in the selected installation folder.");
   RequireClosed("steam"); ChangeSteam(full,restore); return 0;
  } catch(Exception error) { MessageBox.Show(error.Message,"DualLink setup",MessageBoxButtons.OK,MessageBoxIcon.Error); return 1; }
 }
}

public class Link {
 public string Name; public int Index; public IPAddress Address; public long Bytes, Previous; public int Active;
 public override string ToString() { return Name+"  ("+Address+")"; }
 public static Link[] Discover() {
  var result=new List<Link>();
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces()) try {
   if(n.OperationalStatus!=OperationalStatus.Up || (n.NetworkInterfaceType!=NetworkInterfaceType.Ethernet && n.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211)) continue;
   var p=n.GetIPProperties(); var a=p.UnicastAddresses.FirstOrDefault(x=>x.Address.AddressFamily==AddressFamily.InterNetwork);
   if(a!=null && p.GatewayAddresses.Any()) result.Add(new Link{Name=n.Name, Index=p.GetIPv4Properties().Index, Address=a.Address});
  } catch(NetworkInformationException) {}
  return result.ToArray();
 }
}
public class Proxy {
 public volatile Link[] Links; public Action<string> Log; public TcpListener Listener; int next; SemaphoreSlim limit=new SemaphoreSlim(128); CancellationTokenSource stop=new CancellationTokenSource();
 public Proxy(Link[] links,Action<string> log) { Links=links; Log=log; }
 public void Start() { Listener=new TcpListener(IPAddress.Loopback,17891); Listener.Start(); Accept(); }
 async void Accept() { try { while(!stop.IsCancellationRequested) { var c=await Listener.AcceptTcpClientAsync(); if(!limit.Wait(0)) { c.Close(); continue; } Handle(c); } } catch(ObjectDisposedException) {} catch(SocketException) {} }
 public void Stop() { stop.Cancel(); Listener.Stop(); }
 public static async Task<TcpClient> Connect(Link link,string host,int port) {
  var addresses=await Dns.GetHostAddressesAsync(host); Exception last=null;
  foreach(var ip in addresses.Where(a=>a.AddressFamily==AddressFamily.InterNetwork)) {
   var c=new TcpClient(AddressFamily.InterNetwork);
   try {
    c.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(link.Index));
    c.Client.Bind(new IPEndPoint(link.Address,0)); c.NoDelay=true;
    var t=c.ConnectAsync(ip,port); if(await Task.WhenAny(t,Task.Delay(6000))!=t) throw new TimeoutException("Connection timed out"); await t; return c;
   } catch(Exception e) { last=e; c.Close(); }
  }
  throw last??new IOException("No IPv4 address for destination");
 }
 static async Task<string> Header(NetworkStream stream) {
  var b=new byte[1]; var m=new MemoryStream(); int state=0;
  while(m.Length<32768) { if(await stream.ReadAsync(b,0,1)==0) throw new IOException("Closed request"); m.WriteByte(b[0]); state=(state==0&&b[0]==13)?1:(state==1&&b[0]==10)?2:(state==2&&b[0]==13)?3:(state==3&&b[0]==10)?4:0; if(state==4) return Encoding.ASCII.GetString(m.ToArray()); }
  throw new IOException("Request headers too large");
 }
 static async Task Send(NetworkStream s,string t) { var b=Encoding.ASCII.GetBytes(t); await s.WriteAsync(b,0,b.Length); }
 async Task Pump(NetworkStream from,NetworkStream to,Link link,bool download) { byte[] b=new byte[65536]; int n; while((n=await from.ReadAsync(b,0,b.Length,stop.Token))>0) { await to.WriteAsync(b,0,n,stop.Token); if(download) Interlocked.Add(ref link.Bytes,n); } }
 async void Handle(TcpClient client) {
  TcpClient upstream=null; Link link=null; bool responded=false;
  try {
   using(client) {
    var stream=client.GetStream(); var ht=Header(stream); if(await Task.WhenAny(ht,Task.Delay(15000))!=ht) throw new IOException("Header timeout"); string header=await ht;
    var lines=header.Split(new[]{"\r\n"},StringSplitOptions.None); var first=lines[0].Split(' '); if(first.Length!=3) throw new IOException("Invalid request");
    bool tunnel=first[0]=="CONNECT"; Uri uri;
    if(!Uri.TryCreate(tunnel?"https://"+first[1]:first[1],UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https") || uri.UserInfo.Length>0) throw new IOException("Invalid destination");
    if(!tunnel && first[0]!="GET" && first[0]!="HEAD") throw new IOException("Only HTTP downloads and HTTPS tunnels supported");
    if(uri.Port!=80 && uri.Port!=443) throw new IOException("Only web ports 80 and 443 supported");
    var choices=Links; if(choices.Length==0) throw new IOException("Select at least one adapter"); int start=(Interlocked.Increment(ref next)&int.MaxValue)%choices.Length;
    for(int i=0;i<choices.Length;i++) { link=choices[(start+i)%choices.Length]; try { upstream=await Connect(link,uri.DnsSafeHost,uri.Port); break; } catch(Exception) { Log(link.Name+": connection failed; trying another selected adapter"); } }
    if(upstream==null) throw new IOException("No selected connection reached the destination");
    Interlocked.Increment(ref link.Active);
    using(upstream) {
     var remote=upstream.GetStream();
     if(tunnel) { await Send(stream,"HTTP/1.1 200 Connection Established\r\n\r\n"); responded=true; var down=Pump(remote,stream,link,true); var up=Pump(stream,remote,link,false); await Task.WhenAny(down,up); client.Close(); upstream.Close(); try { await Task.WhenAll(down,up); } catch {} }
     else {
      var sb=new StringBuilder(first[0]+" "+uri.PathAndQuery+" HTTP/1.1\r\n");
      foreach(var line in lines.Skip(1)) { if(line.Length==0) continue; var key=line.Split(':')[0].ToLowerInvariant(); if(key=="proxy-authorization" || key=="proxy-connection" || key=="connection" || key=="host" || key=="content-length" || key=="transfer-encoding") continue; sb.Append(line+"\r\n"); }
      sb.Append("Host: "+uri.Authority+"\r\nConnection: close\r\n\r\n"); await Send(remote,sb.ToString()); responded=true; await Pump(remote,stream,link,true);
     }
    }
   }
  } catch(Exception e) { if(!stop.IsCancellationRequested) Log(e.GetType().Name+": "+e.Message); if(!responded) try { Send(client.GetStream(),"HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").GetAwaiter().GetResult(); } catch {} }
  finally { if(upstream!=null) { upstream.Close(); if(link!=null) Interlocked.Decrement(ref link.Active); } client.Close(); limit.Release(); }
 }
}
public class MainForm:Form {
 CheckedListBox list=new CheckedListBox(); Label info=new Label(); TextBox log=new TextBox(); CheckBox enabled=new CheckBox(); Proxy proxy; Link[] links;
 Button setup=new Button{Text="Setup now"},restore=new Button{Text="Restore settings"}; Label setupStatus=new Label(); bool settingUp;
 public MainForm() {
  Text="DualLink - download connection helper"; ClientSize=new Size(660,605); Font=new Font("Segoe UI",10); StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
  var title=new Label{Text="DualLink",Font=new Font("Segoe UI",22,FontStyle.Bold),Location=new Point(20,15),Size=new Size(600,45)};
  var desc=new Label{Text="Use your Ethernet and Wi-Fi connections together for downloads.",Location=new Point(22,65),Size=new Size(610,30)};
  var group=new GroupBox{Text="Set up this PC",Location=new Point(22,100),Size=new Size(612,132)};
  setupStatus.SetBounds(14,25,582,48); setup.SetBounds(14,82,145,34); restore.SetBounds(171,82,160,34);
  group.Controls.AddRange(new Control[]{setupStatus,setup,restore});
  list.SetBounds(22,247,612,86); list.CheckOnClick=true;
  enabled.Text="Combine selected connections"; enabled.SetBounds(22,344,370,30); enabled.Checked=true;
  info.SetBounds(22,382,612,85); log.SetBounds(22,475,612,105); log.Multiline=true; log.ReadOnly=true; log.ScrollBars=ScrollBars.Vertical;
  Controls.AddRange(new Control[]{title,desc,group,list,enabled,info,log}); links=Link.Discover(); foreach(var l in links) list.Items.Add(l,true);
  proxy=new Proxy(links,WriteLog); try { proxy.Start(); } catch(Exception e) { MessageBox.Show("Cannot start proxy: "+e.Message); Shown+=(s,a)=>Close(); return; }
  WriteLog("Ready. Keep DualLink open while IDM or Steam uses it. Setup saves the previous settings on this PC.");
  setup.Click+=async(s,a)=>await SetupPc(false); restore.Click+=async(s,a)=>await SetupPc(true); Activated+=(s,a)=>RefreshSetup(); RefreshSetup();
  list.ItemCheck+=(s,a)=>BeginInvoke((Action)UpdateLinks); enabled.CheckedChanged+=(s,a)=>UpdateLinks();
  var timer=new System.Windows.Forms.Timer{Interval=1000}; timer.Tick+=(s,a)=>{ var sb=new StringBuilder("Proxy: 127.0.0.1:17891"+(enabled.Checked?" | Combined mode":" | Single connection mode")+"\r\n"); foreach(var l in links) { long n=Interlocked.Read(ref l.Bytes); sb.AppendFormat("{0}: {1:F2} MB/s | {2:F1} MB received | {3} connections\r\n",l.Name,(n-l.Previous)/1000000.0,n/1000000.0,l.Active); l.Previous=n; } info.Text=sb.ToString(); }; timer.Start();
  FormClosing+=(s,a)=>{ if(settingUp) { a.Cancel=true; return; } if(MessageBox.Show("Closing stops the local proxy. IDM and Steam need DualLink open while using its settings. To return to your previous settings, exit those apps and click Restore settings first. Close now?","Close DualLink",MessageBoxButtons.YesNo)!=DialogResult.Yes) { a.Cancel=true; return; } timer.Stop(); proxy.Stop(); };
 }
 void RefreshSetup() {
  if(settingUp) return;
  try {
   string idm=PcSetup.FindIdm(),steam=PcSetup.FindSteam();
   setupStatus.Text="IDM: "+(idm==null?"not found":PcSetup.IdmReady()?"ready":"found")+"     |     Steam: "+(steam==null?"not found":PcSetup.SteamReady(steam)?"ready":"found")+"\r\nExit IDM and Steam before setup. Steam may ask for administrator access.";
   restore.Enabled=File.Exists(PcSetup.IdmBackup) || (steam!=null && File.Exists(PcSetup.SteamBackup(steam)));
  } catch(Exception error) { setupStatus.Text="Could not read app settings: "+error.Message; WriteLog(setupStatus.Text); }
 }
 async Task SetupPc(bool undo) {
  string idm,steam;
  try {
   idm=PcSetup.FindIdm(); steam=PcSetup.FindSteam();
   if(undo) { if(!File.Exists(PcSetup.IdmBackup)) idm=null; if(steam!=null && !File.Exists(PcSetup.SteamBackup(steam))) steam=null; }
   if(idm==null && steam==null) { MessageBox.Show(undo?"No saved settings were found on this PC.":"IDM and Steam were not found. Install and open one of them once, exit it, then click Setup now again.","DualLink setup"); return; }
   if(!undo && proxy.Links.Length==0) { MessageBox.Show("Select an active Ethernet or Wi-Fi connection first.","DualLink setup"); return; }
   if(idm!=null && (undo || !PcSetup.IdmReady())) PcSetup.RequireClosed("IDMan"); if(steam!=null && (undo || !PcSetup.SteamReady(steam))) PcSetup.RequireClosed("steam");
  } catch(Exception error) { MessageBox.Show(error.Message,"DualLink setup",MessageBoxButtons.OK,MessageBoxIcon.Information); return; }
  settingUp=true; setup.Enabled=false; restore.Enabled=false; setupStatus.Text=undo?"Restoring the previous settings...":"Setting up this PC...";
  var results=new List<string>(); bool failed=false;
  try {
   if(idm!=null) try { results.Add(PcSetup.ConfigureIdm(undo)); } catch(Exception error) { failed=true; results.Add("IDM: "+error.Message); }
   else if(!undo) results.Add("IDM: not installed; skipped.");
   if(steam!=null) try { results.Add(await PcSetup.ConfigureSteam(steam,undo)); } catch(System.ComponentModel.Win32Exception error) { failed=true; results.Add(error.NativeErrorCode==1223?"Steam: administrator request was cancelled; setup is incomplete.":"Steam: "+error.Message); }
   catch(Exception error) { failed=true; results.Add("Steam: "+error.Message); }
   else if(!undo) results.Add("Steam: not installed; skipped.");
   foreach(var result in results) WriteLog(result);
   string note=undo?"You can reopen the apps now. Restored settings are whatever you used before setup.":"Keep DualLink open, then reopen the configured apps. Steam's proxy also affects its Store and other online features.";
   MessageBox.Show(string.Join("\r\n\r\n",results)+"\r\n\r\n"+note,failed?"DualLink - needs attention":undo?"Settings restored":"DualLink setup",MessageBoxButtons.OK,failed?MessageBoxIcon.Warning:MessageBoxIcon.Information);
  } finally { settingUp=false; setup.Enabled=true; RefreshSetup(); }
 }
 void UpdateLinks() { var chosen=list.CheckedItems.Cast<Link>().ToArray(); proxy.Links=enabled.Checked?chosen:chosen.Take(1).ToArray(); WriteLog("New connections will use "+string.Join(", ",proxy.Links.Select(x=>x.Name))+". Restart a download to change existing connections."); }
 void WriteLog(string text) { if(IsDisposed) return; if(InvokeRequired) { try { BeginInvoke((Action)(()=>WriteLog(text))); } catch {} return; } if(log.TextLength>12000) log.Clear(); log.AppendText(DateTime.Now.ToString("HH:mm:ss")+" "+text+Environment.NewLine); }
 [STAThread] public static void Main(string[] args) {
  if(args.Length==2 && (args[0]=="--setup-steam" || args[0]=="--restore-steam")) { Environment.ExitCode=PcSetup.SteamHelper(args[1],args[0]=="--restore-steam"); return; }
  if(args.Length>0 && args[0]=="--probe") { var result=new List<string>(); foreach(var link in Link.Discover()) try { using(var c=Proxy.Connect(link,"www.cloudflare.com",80).GetAwaiter().GetResult()) { var s=c.GetStream(); s.ReadTimeout=10000; var b=Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"); s.Write(b,0,b.Length); string response=new StreamReader(s).ReadToEnd(); result.Add(link+"\r\n"+response); } } catch(Exception e) { result.Add(link+": "+e.Message); } File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"probe.txt"),result); return; }
  Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm());
 }
}

