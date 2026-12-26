using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.XRay.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Libraries to analyse. Empty until an admin opts some in.</summary>
    public Guid[] LibraryIds { get; set; } = [];

    /// <summary>Use the GPU when a usable one is found.</summary>
    public bool UseGpu { get; set; } = true;

    /// <summary>The <see cref="global::XRay.Core.Faces.FaceModels.Id"/> to recognise faces with. Titles that already have a result keep it.</summary>
    public string FaceModels { get; set; } = global::XRay.Core.Faces.FaceModels.InsightFace.Id;

    /// <summary>The admin's TMDB key, for more portraits. Empty to use the TMDb plugin's, if it has one.</summary>
    public string TmdbKey { get; set; } = string.Empty;

    /// <summary>Matches less certain than this (0 to 1) are hidden from viewers.</summary>
    public double MinConfidence { get; set; } = 0.4;
}
