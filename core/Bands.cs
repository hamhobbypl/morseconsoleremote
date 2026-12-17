using System;
using System.IO;
using System.Linq;

namespace FT710Local {
public sealed class BandMemory {
    public static readonly string[] Names={"1.8","3.5","7","10","14","18","21","24","28","50","70","GEN"};
    public static readonly long[] Starts={1810000,3500000,7000000,10100000,14000000,18068000,21000000,24890000,28000000,50000000,70000000};
    public static readonly long[] Ends={2000000,4000000,7300000,10150000,14350000,18168000,21450000,24990000,29700000,54000000,70500000};
    public readonly long[] Frequencies={1824000,3535000,7020000,10115000,14035000,18081500,21035000,24902500,28035000,50090000,70200000,1000000};
    public bool Initialized;
    public static int Find(long hz){for(int i=0;i<Starts.Length;i++)if(hz>=Starts[i] && hz<=Ends[i])return i;return 11;}
    public static string Mode(int band){return band<=2?"7":"3";}
    public void Load(string path){try{var rows=File.ReadAllLines(path);Initialized=rows[0]=="BANDS1";for(int i=0;i<12 && i+1<rows.Length;i++){long hz;if(long.TryParse(rows[i+1],out hz) && hz>=30000 && hz<=75000000 && Find(hz)==i)Frequencies[i]=hz;}}catch{}}
    public void Save(string path){var rows=new string[13];rows[0]="BANDS1";for(int i=0;i<12;i++)rows[i+1]=Frequencies[i].ToString(System.Globalization.CultureInfo.InvariantCulture);File.WriteAllLines(path,rows);}
}}
