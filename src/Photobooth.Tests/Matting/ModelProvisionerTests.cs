using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class ModelProvisionerTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly byte[] _body;
        public StubHandler(byte[] body) => _body = body;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_body) });
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [Fact]
    public async Task Downloads_And_Verifies_When_Absent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        var body = Encoding.UTF8.GetBytes("fake-model-bytes");
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = Sha256Hex(body), InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var http = new HttpClient(new StubHandler(body));
            var prov = new ModelProvisioner(http, NullLogger<ModelProvisioner>.Instance);

            var path = await prov.EnsureModelAsync(d, dir);

            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            Assert.Equal(body, await File.ReadAllBytesAsync(path!));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Returns_Null_On_Hash_Mismatch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = "deadbeef", InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var http = new HttpClient(new StubHandler(Encoding.UTF8.GetBytes("bytes")));
            var prov = new ModelProvisioner(http, NullLogger<ModelProvisioner>.Instance);

            var path = await prov.EnsureModelAsync(d, dir);

            Assert.Null(path);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Uses_Existing_File_When_Hash_Empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "m.onnx"), "already-here");
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = "", InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var prov = new ModelProvisioner(new HttpClient(new StubHandler([])), NullLogger<ModelProvisioner>.Instance);
            var path = await prov.EnsureModelAsync(d, dir);
            Assert.Equal(Path.Combine(dir, "m.onnx"), path);
        }
        finally { Directory.Delete(dir, true); }
    }
}
