using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Exercises the real proxy against a scripted server. Everything stays on this PC's loopback addresses.
public class ProxyChecks {
 static int checks,port; static readonly Encoding Raw=Encoding.GetEncoding(28591); static Proxy proxy; static readonly List<string> log=new List<string>();
 static void Check(bool value,string label) { if(!value) throw new Exception("FAIL "+label+"\r\n"+string.Join("\r\n",log)); checks++; Console.WriteLine("PASS "+label); }

 // Replies to each request with whatever the script returns. A null reply closes the connection; a reply starting with '!' is sent and then closes it.
 class Server {
  readonly TcpListener listener=new TcpListener(IPAddress.Any,0); public int Connections; public readonly List<string> Requests=new List<string>(),Sources=new List<string>(); public Func<string,int,byte[]> Script; public bool Echo;
  public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }
  public Server(Func<string,int,byte[]> script) { Script=script; listener.Start(); new Thread(Run){IsBackground=true}.Start(); }
  void Run() { while(true) { var c=listener.AcceptTcpClient(); Interlocked.Increment(ref Connections); new Thread(()=>Serve(c)){IsBackground=true}.Start(); } }
  void Serve(TcpClient c) {
   try { using(c) {
    var s=c.GetStream(); if(Echo) { var b=new byte[8192]; int n; while((n=s.Read(b,0,b.Length))>0) s.Write(b,0,n); return; }
    for(int number=1;;number++) {
     string request=ReadHeader(s); if(request==null) return; lock(Requests) { Requests.Add(request); Sources.Add(((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString()); }
     var reply=Script(request,number); if(reply==null) return; bool close=reply.Length>0 && reply[0]=='!';
     for(int at=close?1:0,step=1;at<reply.Length;at+=step,step=Math.Min(step*3,20000)) s.Write(reply,at,Math.Min(step,reply.Length-at)); // Uneven pieces split headers and chunks.
     if(close) return;
    }
   } } catch(IOException) {} catch(SocketException) {}
  }
 }
 static string ReadHeader(Stream s) { var text=new StringBuilder(); while(true) { int b=s.ReadByte(); if(b<0) return null; text.Append((char)b); if(b=='\n' && text.Length>3 && text.ToString(text.Length-4,4)=="\r\n\r\n") return text.ToString(); } }
 static byte[] Bytes(string text) { return Raw.GetBytes(text); }
 static byte[] Join(params byte[][] parts) { return parts.SelectMany(x=>x).ToArray(); }
 static byte[] Random(int length) { var b=new byte[length]; new Random(length).NextBytes(b); return b; }
 static byte[] Sized(byte[] body,string extra="") { return Join(Bytes("HTTP/1.1 200 OK\r\nContent-Length: "+body.Length+"\r\n"+extra+"\r\n"),body); }
 static byte[] Chunked(byte[] body,string trailer="") {
  var m=new MemoryStream(); Action<string> w=t=>{ var b=Bytes(t); m.Write(b,0,b.Length); }; w("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n");
  for(int at=0,size=1;at<body.Length;at+=size,size=size*2+1) { size=Math.Min(size,body.Length-at); w(size.ToString("x")+(at==0?";name=value":"")+"\r\n"); m.Write(body,at,size); w("\r\n"); }
  w("0\r\n"+trailer+"\r\n"); return m.ToArray();
 }
 class Client:IDisposable {
  readonly TcpClient c=new TcpClient(); public readonly NetworkStream S;
  public Client() { c.Connect(IPAddress.Loopback,port); S=c.GetStream(); S.ReadTimeout=20000; }
  public void Send(string text) { var b=Bytes(text); S.Write(b,0,b.Length); }
  public string Get(Server server,string path="/",string extra="",string method="GET",string version="1.1") { Send(method+" http://127.0.0.1:"+server.Port+path+" HTTP/"+version+"\r\nHost: ignored\r\n"+extra+"\r\n"); return ReadHeader(S); }
  public byte[] Read(int length) { var b=new byte[length]; int at=0; while(at<length) { int n=S.Read(b,at,length-at); if(n==0) throw new IOException("Ended after "+at); at+=n; } return b; }
  public byte[] Rest() { var m=new MemoryStream(); S.CopyTo(m); return m.ToArray(); }
  public void Dispose() { c.Close(); }
 }
 static Link Local(string name,string address) { return new Link{Name=name,Address=IPAddress.Parse(address)}; }
 static void Use(Server server,params Link[] links) { proxy.Ports=new[]{server.Port}; if(links.Length>0) proxy.Links=links; }
 static byte[] Dechunk(byte[] data) { var m=new MemoryStream(); int at=0; while(true) { int end=at; while(data[end]!='\n') end++; int size=Convert.ToInt32(Raw.GetString(data,at,end-at).Trim().Split(';')[0],16); at=end+1; if(size==0) return m.ToArray(); m.Write(data,at,size); at+=size+2; } }

 static void Http() {
  var body=Random(700000); var server=new Server((r,n)=>Sized(body,"X-Test: \u00e9\r\nKeep-Alive: timeout=5\r\n")); Use(server);
  using(var c=new Client()) {
   string head=c.Get(server,"/a?b=c","Range: bytes=0-\r\nProxy-Connection: keep-alive\r\nProxy-Authorization: secret\r\n"); var first=c.Read(body.Length);
   Check(first.SequenceEqual(body) && head.Contains("X-Test: \u00e9\r\n"),"A sized download arrives byte for byte with its headers");
   string seen=server.Requests[0]; Check(seen.StartsWith("GET /a?b=c HTTP/1.1\r\n") && seen.Contains("Range: bytes=0-\r\n") && seen.Contains("Host: 127.0.0.1:"+server.Port+"\r\n") && !seen.Contains("secret") && !seen.Contains("ignored") && !seen.Contains("Proxy-"),"The server receives a normal request without proxy headers");
   for(int i=0;i<5;i++) { c.Get(server); if(!c.Read(body.Length).SequenceEqual(body)) throw new Exception("Repeated download differs"); }
   Check(server.Connections==1 && head.Contains("Connection: keep-alive"),"Repeated downloads reuse one server connection");
   c.Send(string.Concat(Enumerable.Range(0,3).Select(i=>"GET http://127.0.0.1:"+server.Port+"/p"+i+" HTTP/1.1\r\n\r\n"))); bool same=true; for(int i=0;i<3;i++) { ReadHeader(c.S); same&=c.Read(body.Length).SequenceEqual(body); }
   Check(same,"Requests sent together are answered in order");
   head=c.Get(server,"/","Connection: close\r\n"); Check(head.Contains("Connection: close") && c.Rest().SequenceEqual(body),"Connection: close from the app is honored");
  }
  using(var c=new Client()) { string head=c.Get(server,"/","","GET","1.0"); Check(head.Contains("Connection: close") && c.Rest().SequenceEqual(body),"An HTTP/1.0 app gets a response that ends by closing"); }
  using(var c=new Client()) { string head=c.Get(server,"/","Content-Length: 4\r\n"); Check(head.Contains("Connection: close") && c.Rest().SequenceEqual(body),"A GET with a body cannot be misread as a second request"); }

  server=new Server((r,n)=>r.StartsWith("HEAD")?Bytes("HTTP/1.1 200 OK\r\nContent-Length: 999\r\n\r\n"):r.Contains("/304")?Bytes("HTTP/1.1 304 Not Modified\r\nContent-Length: 999\r\n\r\n"):r.Contains("/100")?Join(Bytes("HTTP/1.1 103 Early Hints\r\nLink: x\r\n\r\n"),Sized(Bytes("real"))):r.Contains("/lf")?Bytes("HTTP/1.1 200 OK\nContent-Length: 2\n\nhi"):Chunked(body,r.Contains("/trailer")?"X-Sum: 1\r\nX-More: 2\r\n":"")); Use(server);
  using(var c=new Client()) {
   Check(c.Get(server,"/","","HEAD").Contains("Content-Length: 999") && c.Get(server,"/304").Contains(" 304 "),"HEAD and 304 responses have no body to wait for");
   Check(c.Get(server,"/100").Contains(" 103 ") && ReadHeader(c.S).Contains(" 200 ") && Raw.GetString(c.Read(4))=="real","An interim response is followed by the real one");
   Check(c.Get(server,"/lf").Contains("Content-Length: 2") && Raw.GetString(c.Read(2))=="hi","A server using bare line feeds still works");
   byte[] wire=Chunked(body).Skip(Raw.GetString(Chunked(body),0,200).IndexOf("\r\n\r\n")+4).ToArray(); c.Get(server); var got=c.Read(wire.Length);
   Check(got.SequenceEqual(wire) && Dechunk(got).SequenceEqual(body),"A chunked download arrives unchanged");
   c.Get(server,"/trailer"); c.Read(wire.Length-2); Check(ReadHeader(c.S)=="X-Sum: 1\r\nX-More: 2\r\n\r\n","Chunked trailers are passed on");
   Check(c.Get(server,"/304").Contains(" 304 ") && server.Connections==1,"The connection is still in step after chunked downloads");
  }

  server=new Server((r,n)=>Join(Bytes("!HTTP/1.1 200 OK\r\n\r\n"),body)); Use(server);
  using(var c=new Client()) Check(c.Get(server).Contains("Connection: close") && c.Rest().SequenceEqual(body),"A download without a length ends when the server closes");
  server=new Server((r,n)=>Join(Bytes("!ICY 200 OK\r\n\r\n"),body)); Use(server);
  using(var c=new Client()) Check(c.Get(server)=="ICY 200 OK\r\n\r\n" && c.Rest().SequenceEqual(body),"A response that is not HTTP/1.x passes through untouched");
  server=new Server((r,n)=>Bytes("!HTTP/1.1 200 OK\r\nX-Big: "+new string('x',90000)+"\r\n\r\nend")); Use(server);
  using(var c=new Client()) { c.Send("GET http://127.0.0.1:"+server.Port+"/ HTTP/1.1\r\n\r\n"); string all=Raw.GetString(c.Rest()); Check(all.Length>90000 && all.EndsWith("\r\n\r\nend"),"Oversized response headers pass through untouched"); }
  server=new Server((r,n)=>Bytes("!HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nshort")); Use(server);
  using(var c=new Client()) { c.Get(server); Check(Raw.GetString(c.Rest())=="short","A download cut off by the server is reported by closing, not as complete"); }
  server=new Server((r,n)=>n==1?Sized(Bytes("ok")):null); Use(server);
  using(var c=new Client()) { bool ok=true; for(int i=0;i<4;i++) { c.Get(server); ok&=Raw.GetString(c.Read(2))=="ok"; } Check(ok && server.Connections==4,"A kept connection that the server drops is replaced without an error"); }
  server=new Server((r,n)=>null); Use(server);
  using(var c=new Client()) Check(c.Get(server).StartsWith("HTTP/1.1 502"),"A server that never replies produces an error response");
 }
 static void Tunnels() {
  var server=new Server(null){Echo=true}; Use(server); var data=Random(3000000);
  using(var c=new Client()) {
   c.Send("CONNECT 127.0.0.1:"+server.Port+" HTTP/1.1\r\nHost: x\r\n\r\nearly"); string head=ReadHeader(c.S);
   Check(head.StartsWith("HTTP/1.1 200") && Raw.GetString(c.Read(5))=="early","Data sent along with CONNECT reaches the server");
   var send=Task.Run(()=>c.S.Write(data,0,data.Length)); var got=c.Read(data.Length); send.Wait(); Check(got.SequenceEqual(data),"A tunnel carries data both ways unchanged");
  }
 }
 static void Refusals() {
  var server=new Server((r,n)=>Sized(Bytes("ok"))); Use(server);
  foreach(var bad in new[]{"POST http://127.0.0.1:"+server.Port+"/ HTTP/1.1","GET http://127.0.0.1:1/ HTTP/1.1","CONNECT 127.0.0.1:22 HTTP/1.1","GET http://user:pass@127.0.0.1:"+server.Port+"/ HTTP/1.1","GET / HTTP/1.1","nonsense"})
   using(var c=new Client()) { c.Send(bad+"\r\n\r\n"); if(!ReadHeader(c.S).StartsWith("HTTP/1.1 502")) throw new Exception("Not refused: "+bad); }
  Check(server.Connections==0,"Other methods, ports, credentials and malformed requests are refused");
 }
 static void Links() {
  var gate=new ManualResetEventSlim(); var server=new Server((r,n)=>{ if(r.Contains("/hold")) gate.Wait(20000); return Sized(Bytes("ok")); });
  Link one=Local("One","127.0.0.1"),two=Local("Two","127.0.0.2"),gone=Local("Gone","203.0.113.1"); Use(server,one,two);
  Parallel.For(0,20,new ParallelOptions{MaxDegreeOfParallelism=4},i=>{ using(var c=new Client()) { c.Get(server); c.Read(2); } });
  Check(server.Sources.Contains("127.0.0.1") && server.Sources.Contains("127.0.0.2") && one.Bytes>0 && two.Bytes>0,"Downloads use both selected adapters");
  var held=new List<Client>(); for(int i=0;i<8;i++) { var c=new Client(); held.Add(c); c.Send("GET http://127.0.0.1:"+server.Port+"/hold HTTP/1.1\r\n\r\n"); }
  Check(SpinWait.SpinUntil(()=>one.Active==4 && two.Active==4,5000),"Simultaneous downloads are divided evenly");
  gate.Set(); foreach(var c in held) { ReadHeader(c.S); c.Read(2); c.Dispose(); } Check(SpinWait.SpinUntil(()=>one.Active==0 && two.Active==0,5000),"Finished downloads are no longer counted as active");
  gate.Reset(); Interlocked.Add(ref one.Active,3); server.Sources.Clear(); for(int i=0;i<3;i++) using(var c=new Client()) { c.Get(server); c.Read(2); } Interlocked.Add(ref one.Active,-3);
  Check(server.Sources.All(x=>x=="127.0.0.2"),"New downloads prefer the adapter with less in progress");
  Use(server,gone,two); bool ok=true; for(int i=0;i<6;i++) using(var c=new Client()) { ok&=c.Get(server).Contains(" 200 "); }
  int failures=log.Count(x=>x.StartsWith("Gone: ")); Check(ok && failures==2,"An adapter that keeps failing is skipped after two attempts");
  Use(server,gone); using(var c=new Client()) Check(c.Get(server).StartsWith("HTTP/1.1 502"),"An error is returned when no selected adapter works"); Use(server,one,two);
 }
 static void Load() {
  var body=Random(50000); var server=new Server((r,n)=>r.Contains("/c")?Chunked(body):Sized(body)); Use(server); int good=0;
  var threads=Enumerable.Range(0,40).Select(t=>new Thread(()=>{ using(var c=new Client()) for(int i=0;i<10;i++) { bool chunked=(i+t)%2==0; c.Get(server,chunked?"/c":"/s"); byte[] want=chunked?Chunked(body).Skip(47).ToArray():body; if(c.Read(want.Length).SequenceEqual(want)) Interlocked.Increment(ref good); } })).ToArray();
  foreach(var t in threads) t.Start(); foreach(var t in threads) t.Join(); Check(good==400,"400 mixed downloads over 40 connections all match");
 }
 public static int Main() {
  try {
   proxy=new Proxy(new[]{Local("One","127.0.0.1")},text=>{ lock(log) log.Add(text); }); proxy.Start(0); port=((IPEndPoint)proxy.Listener.LocalEndpoint).Port;
   Http(); Tunnels(); Refusals(); Links(); Load(); proxy.Stop();
   Console.WriteLine("Passed "+checks+" proxy checks. Only this PC's loopback addresses were used."); return 0;
  } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
 }
}
