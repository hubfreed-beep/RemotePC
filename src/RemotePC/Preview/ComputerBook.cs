using System.Text.Json;
namespace RemotePC.Preview;

internal sealed record ComputerProfile(string Address,string Name,string Resolution,int Fps,int Mbps,string Codec,bool Fullscreen,bool HardwareDecode)
{
    public string Label=>Name.Length>0?Name:"远程电脑";
    public string Info=>$"{Address}    ·    {Fps} FPS    ·    {Mbps} Mbps";
    public override string ToString()=>(Label.Length>8?Label[..8]+"…":Label)+"   ·   "+Address;
    public static ComputerProfile From(string ip,Preferences p)=>new(ip,"",p.Resolution,p.Fps,p.Mbps,p.Codec,p.Fullscreen,p.HardwareDecode);
}
internal sealed class ComputerBook
{
    public List<ComputerProfile> Computers {get;set;}=[];
    public string Selected {get;set;}="";
    public ComputerProfile? Find(string ip)=>Computers.FirstOrDefault(x=>x.Address==ip);
    public void Apply(string? removed,ComputerProfile? profile,string active)
    {
        if(removed!=null) Computers.RemoveAll(x=>x.Address==removed);
        if(profile!=null) Put(profile);
        Selected=profile?.Address??Find(active)?.Address??Computers.FirstOrDefault()?.Address??"";
    }
    public void Put(ComputerProfile p)
    {
        Addresses.Parse(p.Address);
        int index=Computers.FindIndex(x=>x.Address==p.Address);
        if(index<0) Computers.Add(p); else Computers[index]=p;
    }
    public static ComputerBook Migrate(Preferences p)
    {
        var book=new ComputerBook();
        foreach(var ip in new[]{p.RemoteAddress}.Concat(p.HoldDisplayHosts??[]).Distinct())
        {
            try { book.Put(ComputerProfile.From(ip,p)); }
            catch(ArgumentException) { }
        }
        book.Selected=book.Computers.FirstOrDefault()?.Address??"";
        return book;
    }
    public static ComputerBook Load(Preferences p)
    {
        var path=Path.Combine(LocalStore.DirectoryPath,"computers.json");
        if(!File.Exists(path)) return Migrate(p);
        var book=JsonSerializer.Deserialize<ComputerBook>(File.ReadAllBytes(path));
        if(book?.Computers==null || book.Computers.Any(x=>x==null || x.Name==null || x.Resolution==null ||
            x.Codec==null || x.Address==null || Addresses.Parse(x.Address).ToString()!=x.Address))
            throw new InvalidDataException("电脑列表格式无效。");
        return book;
    }
    public void Save()=>LocalStore.Write("computers.json",JsonSerializer.SerializeToUtf8Bytes(this));
}
