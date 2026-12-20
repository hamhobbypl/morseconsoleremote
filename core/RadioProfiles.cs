using System;
using System.Globalization;
using System.Linq;
namespace FT710Local {
public sealed class RadioProfile {
    public readonly string Id,Name,RadioId;
    public readonly long Minimum,Maximum;
    RadioProfile(){Id="ft710";Name="710";RadioId="0761";Minimum=30000;Maximum=75000000;}
    public override string ToString(){return Name;}
    public static readonly RadioProfile[] All={new RadioProfile()};
    public static RadioProfile Find(string id){return All.FirstOrDefault(p=>p.Id==id)??All[0];}
    public long ParseMHz(string value){
        decimal mhz;if(!Decimal.TryParse(value.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out mhz))throw new ArgumentException("Enter a frequency in MHz.");
        decimal hz=mhz*1000000m;if(hz!=Decimal.Truncate(hz) || hz<Minimum || hz>Maximum)throw new ArgumentException("Frequency outside the model's range; resolution is 1 Hz.");
        Validate((long)hz);return (long)hz;
    }
    public void Validate(long hz){
        if(hz<Minimum || hz>Maximum)throw new ArgumentOutOfRangeException("hz","Frequency outside the model's range.");

    }

}
}
