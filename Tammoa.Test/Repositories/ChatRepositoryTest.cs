using Microsoft.Data.Sqlite;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Repositories;

namespace Tammoa.Test.Repositories;

public class ChatRepositoryTest
{
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "tammoa-chat-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static ChatMessage M(string id, string flow, string text, ChatRole role = ChatRole.User, string? run = null) =>
        new(id, flow, role, text, run, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public void RoundTrip_KeepsOrderTextAndRun_PerFlow_AndQuotesAreSafe()
    {
        var repo = new ChatRepository(Path.Combine(_dir, "t.db"));
        repo.Add(M("1", "a", "It's \"quoted\"; DROP TABLE chat_message;--"));
        repo.Add(M("2", "a", "reply", ChatRole.Assistant, "run1"));
        repo.Add(M("3", "b", "other flow"));
        var list = new ChatRepository(Path.Combine(_dir, "t.db")).List("a", 10);
        Assert.That(list.Select(m => m.Id), Is.EqualTo(new[] { "1", "2" }));
        Assert.That(list[0].Text, Does.StartWith("It's"));
        Assert.That(list[1].Role, Is.EqualTo(ChatRole.Assistant));
        Assert.That(list[1].RunId, Is.EqualTo("run1"));
        Assert.That(repo.List("b", 10), Has.Count.EqualTo(1));
    }

    [Test]
    public void List_LimitGivesTheNewest_OldestFirst_AndTrimKeepsTheNewest()
    {
        var repo = new ChatRepository(Path.Combine(_dir, "t.db"));
        for (var i = 1; i <= 5; i++) repo.Add(M(i.ToString(), "a", "m" + i));
        Assert.That(repo.List("a", 2).Select(m => m.Id), Is.EqualTo(new[] { "4", "5" }));
        repo.Trim("a", 3);
        Assert.That(repo.List("a", 10).Select(m => m.Id), Is.EqualTo(new[] { "3", "4", "5" }));
    }

    [Test]
    public void DeleteFlow_RemovesOnlyThatConversation()
    {
        var repo = new ChatRepository(Path.Combine(_dir, "t.db"));
        repo.Add(M("1", "a", "x"));
        repo.Add(M("2", "b", "y"));
        repo.DeleteFlow("a");
        Assert.That(repo.List("a", 10), Is.Empty);
        Assert.That(repo.List("b", 10), Has.Count.EqualTo(1));
    }
}
