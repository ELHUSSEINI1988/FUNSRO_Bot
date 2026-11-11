using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace FunSro.Core.Update;
public sealed class ProductReleaseVersion : IComparable<ProductReleaseVersion>
{
    private readonly int[] _core; private readonly string[] _pre;
    public ProductReleaseVersion(string value)
    {
        var m=Regex.Match(value ?? "", @"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$");
        if(!m.Success) throw new ArgumentException("Invalid product SemVer.");
        _core=Enumerable.Range(1,3).Select(i=>int.Parse(m.Groups[i].Value)).ToArray();
        _pre=m.Groups[4].Success ? m.Groups[4].Value.Split('.') : Array.Empty<string>();
        if(_pre.Any(p=>p.All(char.IsDigit) && p.Length>1 && p[0]=='0')) throw new ArgumentException("Invalid prerelease number.");
    }
    public int CompareTo(ProductReleaseVersion other)
    {
        for(int i=0;i<3;i++){int c=_core[i].CompareTo(other._core[i]);if(c!=0)return c;}
        if(_pre.Length==0 || other._pre.Length==0) return _pre.Length==other._pre.Length?0:_pre.Length==0?1:-1;
        for(int i=0;i<Math.Min(_pre.Length,other._pre.Length);i++)
        {
            string a=_pre[i],b=other._pre[i];bool an=a.All(char.IsDigit),bn=b.All(char.IsDigit);
            int c=an&&bn?(a.Length!=b.Length?a.Length.CompareTo(b.Length):string.CompareOrdinal(a,b)):an!=bn?(an?-1:1):string.CompareOrdinal(a,b);
            if(c!=0)return c;
        }
        return _pre.Length.CompareTo(other._pre.Length);
    }
}
