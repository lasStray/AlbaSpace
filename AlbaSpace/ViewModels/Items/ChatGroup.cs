using System.Collections.ObjectModel;
using AlbaSpace.Models;

namespace AlbaSpace.ViewModels;

public class ChatGroup
{
    public string CharacterName { get; set; } = string.Empty;
    public ObservableCollection<Chat> Chats { get; } = new();
}
