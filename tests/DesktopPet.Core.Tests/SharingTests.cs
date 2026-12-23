using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Core.Ai;
using Xunit;

public sealed class SharingTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("liora-facts-").FullName;
    string FileAt(string ext) => Path.Combine(dir, "keepsakes." + ext);
    public void Dispose() => Directory.Delete(dir, true);
    static readonly DateTimeOffset Today = new(2030, 12, 31, 16, 30, 0, TimeSpan.FromHours(8));
    static readonly DateTimeOffset Due = Today.AddDays(1);
    static readonly AiSettings Settings = new()
    {
        Enabled = true, Key = "dummy", Model = "mock", BaseUrl = "https://local.invalid",
        Vision = true, ShareState = true, Titles = true, Personas = [new("test", "PRIVATE_PERSONA")]
    };
    static Keepsake Fact(string? target = null) => new(Guid.NewGuid(), "明天下午答辩", Today, true,
        target, Due, "答辩还顺利吗？");
    static Keepsakes Active => Keepsakes.Empty with { Enabled = true };

    [Fact]
    public void StrictByteLimit()
    {
        Assert.Equal(8192, Offering.Text(new string('a', 8192)).Message.Length);
        Assert.Throws<InvalidDataException>(() => Offering.Text(new string('界', 2731)));
        Assert.Throws<DecoderFallbackException>(() => Offering.Decode([0x80]));
        Assert.Equal("你好", Offering.Decode(Encoding.UTF8.GetBytes("\uFEFF你好")));
        Assert.Throws<InvalidDataException>(() => Offering.Text("a\0b"));
        Assert.Throws<InvalidDataException>(() => Offering.Text("\n "));
    }

    [Theory]
    [InlineData("txt",8192,true)]
    [InlineData("TXT",8193,false)]
    [InlineData("png",5242880,true)]
    [InlineData("jpeg",5242881,false)]
    [InlineData("exe",5,false)]
    [InlineData("jpg",0,false)]
    public void BoundedRead(string kind, int size, bool ok)
    {
        string path = FileAt(kind);
        using (var s = File.Create(path)) s.SetLength(size);
        if (ok) Assert.Equal(size, Offering.Read(path, out _).Length);
        else Assert.Throws<InvalidDataException>(() => Offering.Read(path, out _));
    }

    static byte[] Png(int w, int h)
    {
        var data = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), w);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20), h);
        return data;
    }
    [Theory]
    [InlineData(8192,1024,true)]
    [InlineData(8193,1,false)]
    [InlineData(4096,2049,false)]
    [InlineData(0,1,false)]
    [InlineData(65536,65536,false)]
    [InlineData(int.MaxValue,int.MaxValue,false)]
    [InlineData(-1,2,false)]
    public void DecodeBudget(int w, int h, bool ok)
    {
        var data = Png(w,h);
        if (ok) Assert.Equal((w,h), Offering.Inspect(data,true));
        else Assert.Throws<InvalidDataException>(() => Offering.Inspect(data,true));
    }

    [Fact]
    public void RejectInvalidStructureAndCompressedMetadata()
    {
        var data = Png(1,1);
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(data,false));
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(data[..^1],true));
        "iCCP"u8.CopyTo(data.AsSpan(37));
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(data,true));
        data[33] = 127;
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(data,true));
        byte[] jpg = [255,216,255,192,0,11,8,0,2,0,1,1,1,17,0,255,218,0,8,1,1,0,0,63,0,12,255,217];
        Assert.Equal((1,2), Offering.Inspect(jpg,false));
        jpg[7] = 100;
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(jpg,false));
        jpg[7] = 0;
        jpg[3] = 194;
        Assert.Throws<InvalidDataException>(() => Offering.Inspect(jpg,false));
        for (int i = 0; i < jpg.Length; i++)
            Assert.Throws<InvalidDataException>(() => Offering.Inspect(jpg[..i],false));
    }
    sealed class Transport(HttpStatusCode status) : HttpMessageHandler
    {
        public int Count;
        public string Body = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Body = await request.Content!.ReadAsStringAsync(token);
            return new(status)
            {
                Content = new StringContent(status == HttpStatusCode.OK ?
                    """{"choices":[{"message":{"content":"ok"}}]}""" : "image unsupported")
            };
        }
    }
    static Task<CompanionReply> Submit(OpenAiClient client, Offering gift, AiSettings s, CancellationToken token = default) =>
        client.Complete(gift.Isolate(s), new(DateTime.Now, "PRIVATE_BODY", "PRIVATE_PROCESS", 0, [], false)
            { Offered = ["wave"] }, [new("user","PRIVATE_CHAT")], gift.Message, gift.Jpeg, _ => {}, token,"PRIVATE_NOTE");
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyExplicitMaterial(bool picture)
    {
        var handler = new Transport(HttpStatusCode.OK);
        using var client = new OpenAiClient(handler);
        using var gift = new Offering("ONLY_THIS", picture ? [42,12] : null);
        var s = gift.Isolate(Settings);
        Assert.False(s.Context || s.Vision || s.Titles || s.ShareState);
        await Submit(client, gift, Settings);
        Assert.Equal(1, handler.Count);
        Assert.DoesNotContain("PRIVATE",handler.Body);
        Assert.Contains("ONLY_THIS",handler.Body);
        Assert.Equal(picture,handler.Body.Contains("data:image/jpeg"));
        Assert.All(gift.Jpeg ?? [], x => Assert.Equal(0,x));
        Assert.True(Settings.Vision);
    }
    [Fact]
    public async Task RejectedImageDoesNotRetryOrSilentlyDowngrade()
    {
        var handler = new Transport(HttpStatusCode.BadRequest);
        using var client = new OpenAiClient(handler);
        using var gift = new Offering("demo", [1]);
        await Assert.ThrowsAsync<PictureUnavailableException>(() => Submit(client,gift,Settings));
        Assert.False(client.AcceptsImages(gift.Isolate(Settings)));
        await Assert.ThrowsAsync<PictureUnavailableException>(() => Submit(client,gift,Settings));
        Assert.Equal(1,handler.Count);
    }
    [Fact]
    public async Task CancelDisableSensitiveAndKnownTextOnlyNeverSend()
    {
        var handler = new Transport(HttpStatusCode.OK);
        using var client = new OpenAiClient(handler);
        using var gift = new Offering("test",[1,2,3]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Submit(client,gift,Settings,new(true)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(client,gift,Settings with { Enabled = false }));
        await Assert.ThrowsAsync<PictureUnavailableException>(() => Submit(client,gift,Settings with { Official = true, Model = "deepseek-chat" }));
        await Assert.ThrowsAsync<PrivateContentException>(() => Submit(client,new("密码=123456"),Settings));
        Assert.Equal(0,handler.Count);
        gift.Dispose();
        Assert.All(gift.Jpeg!, x => Assert.Equal(0,x));
    }

    [Theory]
    [InlineData("明天下午")]
    [InlineData("2031-01-01 16:30")]
    [InlineData("2031-02-30 16:30 +08:00")]
    [InlineData("2031-01-01 16:30 +18:00")]
    [InlineData("2030-12-31 16:30 +08:00")]
    public void NoGuessing(string value) => Assert.Null(Keepsake.ParseDue(value,Today));

    [Fact]
    public void ZoneChangeAndRetryWindow()
    {
        var item = Fact();
        var book = Active.Add(item);
        Assert.Equal(Due,Keepsake.ParseDue("2031-01-01 00:30 -08:00",Today));
        Assert.Null(book.Next(Due.AddSeconds(-1)));
        Assert.Equal(item,book.Next(Due.ToUniversalTime()));
        Assert.Null((book with { Enabled = false }).Next(Due));
        Assert.Null(book.Next(Due.AddDays(1)));
        for (int i = 1; i <= 3; i++)
        {
            var time = Due.AddMinutes(15 * (i - 1));
            Assert.NotNull(book.Next(time));
            book = book.Reserve(item.Id,time);
            Assert.Null(book.Next(time.AddMinutes(14)));
            Assert.Null(book.Next(Due.AddSeconds(-1)));
            Assert.Null(book.MarkShown(item.Id, i - 1, time).Items[0].Asked);
        }
        Assert.Null(book.Next(Due.AddHours(1)));
        Assert.Empty(book.Change(item.Id, _ => null).MarkShown(item.Id,3,Due.AddHours(1)).Items);
    }
    [Fact]
    public void ExplicitScopeRelevancePriorityCooldownAndRevocation()
    {
        var target = Keepsake.Target(Settings);
        var item = Fact(target);
        var book = Active.Add(Fact()).Add(item).Add(Fact(target) with { Important = false, Fact = "答辩准备" })
            .Add(Fact(target) with { Important = false }).Add(Fact(target) with { Fact = "家里有猫" });
        Assert.Empty(book.Related("下午",Settings,Today));
        Assert.Empty(book.Related("答辩",Settings with { Model = "other" },Today));
        Assert.Empty(book.Related("答辩",Settings with { BaseUrl = "https://other.invalid" },Today));
        Assert.Empty(book.Related("答辩",Settings with { Enabled = false },Today));
        Assert.Empty((book with { Enabled = false }).Related("答辩",Settings,Today));
        var hits = book.Related("答辩",Settings,Today);
        Assert.Equal(2,hits.Length);
        Assert.NotEqual(hits[0].Fact, hits[1].Fact);
        Assert.Equal(item,hits[0]);
        Assert.All(hits, x => Assert.Equal(target,x.Audience));
        book = book.Change(item.Id,x => x with { Recalled = Today });
        Assert.DoesNotContain(book.Related("答辩",Settings,Today.AddHours(5)), x => x.Id == item.Id);
        Assert.Equal(item.Id,book.Related("答辩",Settings,Today.AddHours(6))[0].Id);
        Assert.DoesNotContain(book.Change(item.Id,x => x with { Audience = null }).Related("答辩",Settings,Due),x => x.Id == item.Id);
    }
    [Fact]
    public void UnsafeDestinationIsNeverStoredOrPreviewed()
    {
        Assert.Null(Keepsake.Target(Settings with { Model = "demo\u202etest" }));
        Assert.Null(Keepsake.Target(Settings with { BaseUrl = "https://local.invalid/private-value", Key = "private-value" }));
        var book = Active.Add(Fact(Keepsake.Target(Settings)));
        Assert.Empty(book.Related("答辩", Settings, Today.AddSeconds(-1)));
    }
    [Fact]
    public void NoImplicitWritesOrOverflow()
    {
        Assert.Throws<InvalidOperationException>(() => Keepsakes.Empty.Add(Fact()));
        Assert.Throws<InvalidOperationException>(() => Active.Add(Fact() with { Question = "" }));
        Assert.Throws<InvalidOperationException>(() => Active.Add(Fact() with { Fact = "密码是12345" }));
        Assert.Throws<InvalidOperationException>(() => Active.Add(Fact() with { Due = Today }));
        Assert.Throws<InvalidOperationException>(() => Active.Add(Fact() with { Fact = new string('a',201) }));
        var book = Active;
        for(int i=0;i<Keepsakes.Limit;i++) book = book.Add(Fact());
        Assert.Throws<InvalidOperationException>(() => book.Add(Fact()));
    }

    Keepsakes Reload()
    {
        using var store = new KeepsakeStore(dir);
        return store.Load();
    }
    void Save(Keepsakes book)
    {
        using var store = new KeepsakeStore(dir);
        store.Load();
        store.Save(book);
    }
    [Fact]
    public void RestartPreservesReservedAndAsked()
    {
        var item = Fact();
        Save(Active.Add(item).Reserve(item.Id,Due));
        Assert.Null(Reload().Next(Due.AddMinutes(3)));
        Save(Reload().MarkShown(item.Id,1,Due.AddSeconds(5)));
        Assert.Null(Reload().Next(Due.AddHours(3)));
        Assert.NotNull(Reload().Items.Single().Asked);
    }
    [Fact]
    public void CurrentMirrorRepairsCorruptMainButOldCopiesCannotRestoreDeletedFacts()
    {
        Save(Active.Add(Fact()));
        var stale = File.ReadAllBytes(FileAt("json"));
        File.WriteAllText(FileAt("json"),"{");
        Assert.Single(Reload().Items);
        Save(Active);
        File.WriteAllBytes(FileAt("bak"),stale);
        File.WriteAllBytes(FileAt("next"),stale);
        File.WriteAllBytes(FileAt("mirror"),stale);
        File.WriteAllBytes(FileAt("legacy"),stale);
        Assert.Empty(Reload().Items);
        Assert.False(File.Exists(FileAt("next")) || File.Exists(FileAt("mirror")));
        Assert.Equal(File.ReadAllBytes(FileAt("json")),File.ReadAllBytes(FileAt("bak")));
        File.WriteAllBytes(FileAt("json"),stale);
        File.WriteAllBytes(FileAt("bak"),stale);
        Assert.Throws<InvalidDataException>(() => Reload());
    }
    [Fact]
    public void RestartAfterInterruptedRemovalUsesMarkerBeforeMain()
    {
        Save(Active.Add(Fact()));
        using (var store = new KeepsakeStore(dir))
        {
            store.Load();
            using var locked = File.Open(FileAt("json"),FileMode.Open,FileAccess.Read,FileShare.None);
            Assert.True(Record.Exception(() => store.Save(Active)) is IOException or UnauthorizedAccessException);
        }
        Assert.True(File.Exists(FileAt("next")));
        Assert.Empty(Reload().Items);
        Assert.False(File.Exists(FileAt("next")));
        Assert.Equal(File.ReadAllBytes(FileAt("json")), File.ReadAllBytes(FileAt("bak")));
    }
    [Theory]
    [InlineData("""{"Version":99,"Enabled":true,"Items":[]}""")]
    [InlineData("""{"Version":1,"Enabled":true}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Items":[{}]}""")]
    [InlineData("{")]
    public void UnreadablePreserved(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        File.WriteAllBytes(FileAt("json"),bytes);
        File.WriteAllText(FileAt("current"),Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.ThrowsAny<Exception>(() => Reload());
        Assert.Equal(bytes,File.ReadAllBytes(FileAt("json")));
    }
    [Fact]
    public void MissingMarkerAndSecondWriterFailClosed()
    {
        Save(Active);
        using (var store = new KeepsakeStore(dir))
        {
            store.Load();
            Assert.Throws<IOException>(() => Reload());
        }
        File.Delete(FileAt("current"));
        Assert.Throws<InvalidDataException>(() => Reload());
    }
}
