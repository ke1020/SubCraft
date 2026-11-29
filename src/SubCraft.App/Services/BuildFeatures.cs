namespace SubCraft.Services;

/// <summary>编译期能力：音频版构建（EnableVideo=false）不包含视频后端。</summary>
internal static class BuildFeatures
{
#if AUDIO_ONLY
    public const bool HasVideo = false;
#else
    public const bool HasVideo = true;
#endif
}