using ApexPerformance.API.Utilities;

namespace ApexPerformance.Tests;

public class YoutubeHelperTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&t=42s", "dQw4w9WgXcQ")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("  https://youtu.be/dQw4w9WgXcQ  ", "dQw4w9WgXcQ")]
    public void Video_id_is_read_from_youtube_links(string url, string id)
    {
        Assert.True(YoutubeHelper.TryExtractVideoId(url, out var videoId));
        Assert.Equal(id, videoId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://vimeo.com/123456")]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://notyoutube.com/watch?v=dQw4w9WgXcQ")]
    public void Other_links_have_no_video_id(string? url)
    {
        Assert.False(YoutubeHelper.TryExtractVideoId(url, out var videoId));
        Assert.Equal(string.Empty, videoId);
    }

    [Fact]
    public void Thumbnail_is_the_high_quality_image()
    {
        Assert.Equal("https://img.youtube.com/vi/dQw4w9WgXcQ/hqdefault.jpg",
            YoutubeHelper.GetYoutubeThumbnail("https://youtu.be/dQw4w9WgXcQ"));
    }

    [Fact]
    public void Workout_without_video_has_no_thumbnail()
    {
        Assert.Equal(string.Empty, YoutubeHelper.GetThumbnailOrEmpty(null));
        Assert.Equal(string.Empty, YoutubeHelper.GetThumbnailOrEmpty("  "));
    }

    [Fact]
    public void Invalid_link_throws_for_a_thumbnail()
    {
        Assert.Throws<ArgumentException>(() => YoutubeHelper.GetYoutubeThumbnail("https://vimeo.com/123456"));
    }
}
