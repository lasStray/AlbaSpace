namespace AlbaSpace.Models;

public interface IPromptItem
{
    string LogicalKey { get; }
    string Name { get; set; }
    string Content { get; set; }
    bool IsEnabled { get; set; }
    int SortOrder { get; set; }
}
