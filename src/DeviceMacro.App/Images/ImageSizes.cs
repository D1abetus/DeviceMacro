namespace DeviceMacro.App.Images;

/// <summary>Sizes that images are often made in. Those of the services were looked up in January 2027, and a service can change them.</summary>
static class ImageSizes
{
    public sealed record Size(string Name, int Width, int Height);

    public static readonly (string Name, Size[] Sizes)[] All =
    [
        ("Common", [new("HD", 1280, 720), new("Full HD", 1920, 1080), new("4K", 3840, 2160), new("Square", 1080, 1080), new("Standing", 1080, 1920), new("Photo 3 : 2", 3000, 2000), new("Photo 4 : 3", 4000, 3000), new("Small square", 512, 512)]),
        ("Computer screens", [new("Full HD, the most common", 1920, 1080), new("Full HD at 125 %", 1536, 864), new("Small laptop", 1366, 768), new("HD", 1280, 720), new("QHD, 1440p", 2560, 1440), new("Older 16 : 10", 1440, 900), new("HD+", 1600, 900),
            new("Laptop 16 : 10", 1920, 1200), new("Laptop 16 : 10, sharp", 2560, 1600), new("MacBook", 2880, 1800), new("4K", 3840, 2160), new("5K", 5120, 2880), new("Ultrawide", 2560, 1080), new("Ultrawide, 1440p", 3440, 1440), new("Ultrawide, large", 3840, 1600),
            new("Super ultrawide", 5120, 1440), new("Ultrawide 5K", 5120, 2160), new("Two Full HD screens", 3840, 1080), new("Two QHD screens", 5120, 1440)]),
        ("TV", [new("4K, most new TVs", 3840, 2160), new("Full HD", 1920, 1080), new("HD", 1280, 720), new("8K", 7680, 4320), new("Cinema 4K", 4096, 2160), new("Old TV (PAL)", 720, 576)]),
        ("Phones", [new("iPhone 18, 17 and 16 Pro Max", 1320, 2868), new("iPhone 18 Pro, 17 Pro and 17", 1206, 2622), new("iPhone Air", 1260, 2736), new("iPhone 16, 15 and 14 Pro", 1179, 2556), new("iPhone 17e, 16e, 14 and 13", 1170, 2532), new("iPhone SE", 750, 1334),
            new("iPhone Duo, open", 2007, 2853), new("iPhone Duo, closed", 1398, 2034), new("Galaxy S26 Ultra", 1440, 3120), new("Galaxy S26", 1080, 2340), new("Pixel 11 Pro", 1280, 2856), new("Pixel 11", 1080, 2424), new("Many Android phones", 1080, 2400)]),
        ("Tablets", [new("iPad Pro 13\"", 2064, 2752), new("iPad Air 13\"", 2048, 2732), new("iPad Pro 11\"", 1668, 2420), new("iPad and iPad Air 11\"", 1640, 2360), new("iPad mini", 1488, 2266), new("Many Android tablets", 1600, 2560)]),
        ("Instagram", [new("Post, standing", 1080, 1350), new("Post, tall", 1080, 1440), new("Post, square", 1080, 1080), new("Post, lying", 1080, 566), new("Story or Reel", 1080, 1920), new("Profile picture", 320, 320)]),
        ("Facebook", [new("Post, standing", 1080, 1350), new("Post, square", 1080, 1080), new("Post or link, lying", 1200, 630), new("Story", 1080, 1920), new("Cover of a page", 851, 315), new("Cover of a group", 1640, 856), new("Cover of an event", 1920, 1005), new("Profile picture", 320, 320)]),
        ("YouTube", [new("Thumbnail", 1280, 720), new("Thumbnail, sharpest", 3840, 2160), new("Shorts", 1080, 1920), new("Channel banner", 2560, 1440), new("Channel banner, smallest", 2048, 1152), new("Profile picture", 800, 800)]),
        ("TikTok and Snapchat", [new("TikTok picture or video", 1080, 1920), new("TikTok profile picture", 200, 200), new("Snapchat story", 1080, 1920), new("Snapchat profile picture", 320, 320)]),
        ("X, Threads, Bluesky", [new("X post, lying", 1600, 900), new("X post, square", 1080, 1080), new("X post, standing", 1080, 1350), new("X header", 1500, 500), new("X profile picture", 400, 400), new("Threads post", 1080, 1350), new("Threads profile picture", 320, 320), new("Bluesky banner", 3000, 1000), new("Bluesky profile picture", 1000, 1000)]),
        ("LinkedIn, Pinterest", [new("LinkedIn post, square", 1200, 1200), new("LinkedIn post or link, lying", 1200, 627), new("LinkedIn cover", 1584, 396), new("LinkedIn company cover", 1128, 191), new("LinkedIn profile picture", 400, 400), new("Pinterest pin", 1000, 1500), new("Pinterest cover", 800, 450)]),
        ("Twitch", [new("Profile banner", 1200, 480), new("Offline banner", 1920, 1080), new("Thumbnail", 1280, 720), new("Profile picture", 512, 512), new("Panel", 320, 160), new("Emote", 112, 112), new("Badge", 72, 72)]),
        ("Discord", [new("Server icon", 512, 512), new("Server banner", 960, 540), new("Invite background", 1920, 1080), new("Profile banner", 680, 240), new("Emoji", 128, 128), new("Sticker", 320, 320)]),
        ("Steam", [new("Header capsule", 920, 430), new("Small capsule", 462, 174), new("Main capsule", 1232, 706), new("Vertical capsule", 748, 896), new("Screenshot", 1920, 1080), new("Page background", 1438, 810), new("Library capsule", 600, 900), new("Library hero", 3840, 1240), new("Event cover", 800, 450), new("App icon", 184, 184)]),
        ("Spotify", [new("Cover art", 3000, 3000), new("Artist header", 2660, 1140), new("Artist picture", 750, 750), new("Gallery", 1380, 1000)]),
        ("App stores", [new("Google Play icon", 512, 512), new("Google Play feature graphic", 1024, 500), new("Google Play screenshot", 1080, 1920), new("App Store icon", 1024, 1024), new("App Store, iPhone", 1320, 2868), new("App Store, iPad", 2064, 2752), new("App Store, Mac", 2880, 1800)]),
        ("Icons and Stream Deck", [new("Stream Deck key", 288, 288), new("Stream Deck key, small", 144, 144), new("Windows icon", 256, 256), new("Large icon", 1024, 1024), new("Icon of a web page", 48, 48)]),
        ("Paper, 300 dpi", [new("A4", 2480, 3508), new("A3", 3508, 4961), new("A5", 1748, 2480), new("Letter", 2550, 3300), new("Photo 10 x 15 cm", 1181, 1772), new("Business card", 1004, 650)])
    ];
}
