using System;
using System.Net;
using System.IO;
class T {
  static void Main() {
    string u = "https://github.com/wudaokun888-source/AirPort/releases/download/v1.46/AirPort.exe";
    Try(u, "null-proxy");
    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
    Try(u, "tls12");
    Try("https://ghproxy.net/" + u, "ghproxy.net tls12");
  }
  static void Try(string url, string tag) {
    try {
      HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
      r.Timeout = 8000; r.ReadWriteTimeout = 8000; r.Proxy = null;
      r.UserAgent = "AirPort/1.47"; r.AllowAutoRedirect = true;
      r.AddRange(0, 131071);
      using (HttpWebResponse p = (HttpWebResponse)r.GetResponse())
      using (Stream s = p.GetResponseStream()) {
        byte[] b = new byte[32768]; int got = 0, n;
        while ((n = s.Read(b, 0, b.Length)) > 0) got += n;
        Console.WriteLine(tag + " => " + (int)p.StatusCode + " got=" + got + " final=" + p.ResponseUri);
      }
    } catch (Exception ex) { Console.WriteLine(tag + " => ERR " + ex.Message); }
  }
}
