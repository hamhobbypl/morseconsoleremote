using System;using System.Collections.Generic;using System.Drawing;using System.IO;using System.Reflection;using System.Text.RegularExpressions;
namespace FT710Local {
public sealed class StationRegion {public string Continent,Country;public StationRegion(string continent,string country){Continent=continent;Country=country;}}
public static class CallsignRegions {
 static readonly Dictionary<string,StationRegion> exact=new Dictionary<string,StationRegion>(),prefixes=new Dictionary<string,StationRegion>();
 static readonly StationRegion unknown=new StationRegion("?","Unknown");
 static CallsignRegions(){using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("MorseCONSOLE.cty.dat")){if(stream==null)return;using(var reader=new StreamReader(stream)){string continent="?",country="",line;while((line=reader.ReadLine())!=null){if(line.Length==0)continue;if(!Char.IsWhiteSpace(line[0]) && line.Contains(":")){var parts=line.Split(':');if(parts.Length<8)continue;country=parts[0].Trim();continent=country=="Antarctica"?"AN":parts[3].Trim();Add(parts[7].Trim().TrimStart('*'),new StationRegion(continent,country),false);}else foreach(string token in line.Trim().TrimEnd(';').Split(',')){string alias=token.Trim();if(alias.Length==0)continue;var over=Regex.Match(alias,@"\{([A-Z]{2})\}");string code=country=="Antarctica"?"AN":over.Success?over.Groups[1].Value:continent;int cut=alias.IndexOfAny(new[]{'(','[','<','{','~'});if(cut>=0)alias=alias.Substring(0,cut);bool full=alias.StartsWith("=");Add(alias.TrimStart('='),new StationRegion(code,country),full);}}}}}
 static void Add(string key,StationRegion region,bool full){var target=full?exact:prefixes;if(key.Length>0 && !target.ContainsKey(key))target.Add(key,region);}
 static StationRegion Lookup(string call){StationRegion region;if(exact.TryGetValue(call,out region))return region;for(int n=call.Length;n>0;n--)if(prefixes.TryGetValue(call.Substring(0,n),out region))return region;return unknown;}
 public static StationRegion Find(string call){if(String.IsNullOrWhiteSpace(call))return unknown;call=call.Trim().ToUpperInvariant();if(call.EndsWith("/MM") || call.EndsWith("/AM"))return unknown;StationRegion value;if(exact.TryGetValue(call,out value))return value;
 call=Regex.Replace(call,@"/(P|M|QRP|QRPP)$","");if(exact.TryGetValue(call,out value))return value;
 var parts=call.Split('/');if(parts.Length>1){string first=parts[0],last=parts[parts.Length-1];if(last.Length==1 && Char.IsDigit(last[0])){var area=Regex.Match(first,@"^(.*[A-Z])\d([A-Z]+)$");return area.Success?Lookup(area.Groups[1].Value+last+area.Groups[2].Value):unknown;}if(!CwTokens.IsCallsign(first))return Lookup(first);if(!CwTokens.IsCallsign(last) && last.Length>0)return Lookup(last);}
 return Lookup(call);}
 public static bool IsWwa(string call){return (call??"").IndexOf("WWA",StringComparison.OrdinalIgnoreCase)>=0;}
 public static string SpotCaption(CwSpot spot){return IsWwa(spot.Call)?spot.Call:spot.Call+" · "+(spot.Region??Find(spot.Call)).Continent;}
 public static Color SpotColor(CwSpot spot){return IsWwa(spot.Call)?Color.White:ColorFor((spot.Region??Find(spot.Call)).Continent);}
 public static Color ColorFor(string code){switch(code){case "EU":return Color.FromArgb(135,155,255);case "AS":return Color.FromArgb(255,164,85);case "AF":return Color.FromArgb(255,222,85);case "NA":return Color.FromArgb(111,239,151);case "SA":return Color.FromArgb(255,127,180);case "OC":return Color.FromArgb(195,158,255);case "AN":return Color.FromArgb(65,225,230);default:return Color.FromArgb(157,170,180);}}
}
}

