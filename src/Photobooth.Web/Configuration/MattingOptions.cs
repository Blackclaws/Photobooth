namespace Photobooth.Web.Configuration;

public enum MattingTier { Light, High }
public enum NormalizationKind { ImageNet, Symmetric127 }   // (v/255-mean)/std  |  (v-127.5)/127.5
public enum ChannelOrder { Rgb, Bgr }

public sealed record MatteModelDescriptor
{
    public required string ModelFileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string Sha256 { get; init; }            // pinned at provisioning time
    public required int InputSize { get; init; }
    public required NormalizationKind Normalization { get; init; }
    public required ChannelOrder ChannelOrder { get; init; }
    public bool OutputIsLogits { get; init; }               // apply sigmoid if true
}

public sealed class MattingOptions
{
    public const string SectionName = "Photobooth:Matting";
    public bool Enabled { get; set; } = true;
    public MattingTier Tier { get; set; } = MattingTier.High;
    public string ModelsDirectory { get; set; } = "./data/models";
    public int? InferenceResolutionOverride { get; set; }   // null => descriptor default
    public bool RefineWithGuidedFilter { get; set; } = true;
    public int GuidedFilterRadius { get; set; } = 8;
    public double GuidedFilterEpsilon { get; set; } = 1e-4;
    public int MaxConcurrentMatteJobs { get; set; } = 1;    // reserved; worker is single-threaded in v1

    public MatteModelDescriptor High { get; set; } = new()
    {
        ModelFileName = "birefnet_lite.onnx",
        DownloadUrl = "https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx",
        Sha256 = "",                                        // filled in Task 11 (verified download)
        InputSize = 1024,
        Normalization = NormalizationKind.ImageNet,
        ChannelOrder = ChannelOrder.Rgb,
        OutputIsLogits = false,
    };

    public MatteModelDescriptor Light { get; set; } = new()
    {
        ModelFileName = "modnet_portrait.onnx",
        DownloadUrl = "https://huggingface.co/DavG25/modnet-pretrained-models/resolve/main/models/modnet_photographic_portrait_matting.onnx",
        Sha256 = "",                                        // filled in Task 11 (verified download)
        InputSize = 512,
        Normalization = NormalizationKind.Symmetric127,
        ChannelOrder = ChannelOrder.Bgr,                    // community ONNX export expects BGR
        OutputIsLogits = false,
    };

    public MatteModelDescriptor Active => Tier == MattingTier.High ? High : Light;
    public int InferenceSize => InferenceResolutionOverride ?? Active.InputSize;
}
