using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace GameShelf;

public sealed class Covers : IDisposable
{
    readonly string cache, custom;
    readonly HttpClient http;
    readonly SemaphoreSlim slots = new(3);
    readonly Dictionary<string,DateTime> failed = [];
    readonly object gate = new();
    int generation;
    DateTime paused;
    public Covers(string root, HttpMessageHandler? handler=null)
    {
        cache=Path.Combine(root,"covers");
        custom=Path.Combine(root,"custom");
        http=new(handler??new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(10), MaxResponseContentBufferSize=12*1024*1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GameShelf/0.2");
    }
    static string Key(Listing row)=>row.Store+"-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Id)))+".jpg";
    public bool HasCustom(Game game)=>game.Rows.Any(r=>File.Exists(Path.Combine(custom,Key(r))));
    public void Reset(Game game)
    {
        lock(gate)
            foreach(var row in game.Rows)
            {
                var p=Path.Combine(custom,Key(row));
                if(File.Exists(p)) File.Delete(p);
                failed.Remove(Key(row));
            }
    }
    public void Retry() { lock(gate) failed.Clear(); }
    public void Clear()
    {
        lock(gate)
        {
            generation++;
            failed.Clear();
            if(Directory.Exists(cache))
                foreach(var path in Directory.EnumerateFiles(cache,"*.jpg"))
                    if(Regex.IsMatch(Path.GetFileName(path),@"^(Steam|GOG|Epic)-[0-9A-F]{64}\.jpg$")) File.Delete(path);
        }
    }
    static BitmapSource Decode(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes);
        var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        if(decoder is not (JpegBitmapDecoder or PngBitmapDecoder)) throw new InvalidDataException("Choose a JPEG or PNG.");
        var frame=decoder.Frames[0];
        if((long)frame.PixelWidth*frame.PixelHeight>32000000 || frame.PixelHeight>frame.PixelWidth*5)
            throw new InvalidDataException("Image dimensions are too large.");
        stream.Position=0;
        var art=new BitmapImage();
        art.BeginInit();
        art.StreamSource=stream;
        art.CacheOption=BitmapCacheOption.OnLoad;
        art.DecodePixelWidth=Math.Min(400,frame.PixelWidth);
        art.EndInit();
        art.Freeze();
        return art;
    }
    static void Save(string path,BitmapSource art)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid()+".tmp";
        try
        {
            var encoder=new JpegBitmapEncoder{QualityLevel=90};
            encoder.Frames.Add(BitmapFrame.Create(art));
            using(var output=File.Create(temp)) encoder.Save(output);
            File.Move(temp,path,true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    public void Replace(Game game,string path)
    {
        if(new FileInfo(path).Length>16000000) throw new InvalidDataException("Choose an image under 16 MB.");
        var art=Decode(File.ReadAllBytes(path));
        lock(gate) Save(Path.Combine(custom,Key(game.Rows[0])),art);
    }
    public Task<BitmapSource?> Load(Game game,bool online,CancellationToken ct) =>
        Task.Run(async ()=> {
            foreach(var dir in new[]{custom,cache})
                foreach(var row in game.Rows)
                {
                    ct.ThrowIfCancellationRequested();
                    var path=Path.Combine(dir,Key(row));
                    if(!File.Exists(path)) continue;
                    try {return Decode(File.ReadAllBytes(path));}
                    catch(Exception) { /* Treat unreadable files as misses. */ }
                }
            if(!online) return null;
            int version;
            lock(gate) version=generation;
            await slots.WaitAsync(ct);
            try
            {
                foreach(var row in game.Rows)
                {
                    var key=Key(row);
                    lock(gate)
                        if(version!=generation || DateTime.UtcNow<paused || failed.GetValueOrDefault(key)>DateTime.UtcNow) continue;
                    try
                    {
                        await Task.Delay(200,ct);
                        var art=Decode(await Fetch(row,ct));
                        ct.ThrowIfCancellationRequested();
                        lock(gate) if(version==generation) Save(Path.Combine(cache,key),art);
                        return art;
                    }
                    catch(Exception) when(!ct.IsCancellationRequested)
                    {
                        lock(gate) failed[key]=DateTime.UtcNow.AddMinutes(5);
                    }
                }
                return null;
            }
            finally { slots.Release(); }
        },ct);

    async Task<byte[]> Get(string url,CancellationToken ct)
    {
        lock(gate) if(paused>DateTime.UtcNow) throw new HttpRequestException();
        using var response=await http.GetAsync(url,ct);
        if((int)response.StatusCode==429)
        {
            var retry=response.Headers.RetryAfter;
            lock(gate) paused=(retry?.Date??DateTimeOffset.UtcNow.Add(retry?.Delta??TimeSpan.FromMinutes(2))).UtcDateTime;
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    async Task<byte[]> Fetch(Listing row,CancellationToken ct)
    {
        var id=row.Id;
        if(row.Store=="Epic" && Regex.IsMatch(id,@"\A[a-zA-Z0-9._-]{1,150}\z"))
        {
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".config","legendary","metadata",id+".json");
            using var data=JsonDocument.Parse(File.ReadAllBytes(path));
            var images=data.RootElement.GetProperty("metadata").GetProperty("keyImages");
            var tall=images.EnumerateArray().First(i=>i.GetProperty("type").GetString()=="DieselGameBoxTall");
            return await Get(Validate(tall.GetProperty("url").GetString()!,@"^cdn[0-9]*\.epicgames\.com$"),ct);
        }
        if(!Regex.IsMatch(id,@"\A[0-9]{1,18}\z")) throw new InvalidDataException();
        if(row.Store=="GOG")
        {
            using var data=JsonDocument.Parse(await Get($"https://api.gog.com/v2/games/{id}?locale=en-US",ct));
            var url=data.RootElement.GetProperty("_links").GetProperty("boxArtImage").GetProperty("href").GetString();
            return await Get(Validate(url!,@"^images(-\d+)?\.(gog-statics|gog)\.com$"),ct);
        }
        var root=$"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{id}/";
        try { return await Get(root+"library_600x900.jpg",ct); }
        catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.NotFound)
        {
            var input=JsonSerializer.Serialize(new {ids=new[]{new {appid=long.Parse(id)}},context=new {language="english",country_code="US"},data_request=new {include_assets=true}});
            using var data=JsonDocument.Parse(await Get("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json="+Uri.EscapeDataString(input),ct));
            var file=data.RootElement.GetProperty("response").GetProperty("store_items")[0].GetProperty("assets").GetProperty("library_capsule").GetString();
            if(!Regex.IsMatch(file!,@"\A([a-fA-F0-9]+/)?[a-zA-Z0-9_-]+\.(jpg|png)\z")) throw new InvalidDataException();
            return await Get(root+file,ct);
        }
    }
    static string Validate(string url,string pattern)
    {
        var uri=new Uri(url);
        if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" || !Regex.IsMatch(uri.Host,pattern))
            throw new InvalidDataException("Unexpected artwork source.");
        return uri.AbsoluteUri;
    }
    public void Dispose()=>http.Dispose();
}
