using System.Collections.Generic;

namespace AlbaSpace.Models.Settings;

public sealed class InternalBrowserSettings
{
    public List<InternalBrowserSite> Sites { get; set; } = [];
    public string LastUrl { get; set; } = string.Empty;
    public double WindowX { get; set;}
    public double WindowY { get; set; }
    public double WindowWidth { get; set; } = 1120;
    public double WindowHeight { get; set; } = 780;
}

public sealed class InternalBrowserSite
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}
