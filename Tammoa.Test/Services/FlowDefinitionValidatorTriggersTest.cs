using Newtonsoft.Json.Linq;
using NSubstitute;
using Tammoa.Enums;
using Tammoa.Models;
using Tammoa.Services;

namespace Tammoa.Test.Services;

public class FlowDefinitionValidatorTriggersTest
{
    private FlowDefinitionValidator _sut = null!;

    [SetUp]
    public void SetUp()
    {
        var registry = Substitute.For<ICardRegistry>();
        registry.Find(Arg.Any<string>()).Returns((ICardType?)null);
        foreach (var t in new[] { "trigger.chat", "trigger.schedule" })
        {
            var c = Substitute.For<ICardType>();
            c.Info.Returns(new CardTypeInfo(t, t, "", CardCategory.Trigger, "play", []));
            registry.Find(t).Returns(c);
        }
        _sut = new FlowDefinitionValidator(registry);
    }

    private static JObject Def(params string[] nodes) => JObject.Parse("{\"nodes\":[" + string.Join(",", nodes) + "],\"edges\":[]}");
    private static string Node(string id, string type, string p = "{}") => $"{{\"id\":\"{id}\",\"type\":\"{type}\",\"params\":{p}}}";

    [Test]
    public void TwoChatTriggers_AreRefused_OneIsFine()
    {
        Assert.DoesNotThrow(() => _sut.Validate(Def(Node("a", "trigger.chat"))));
        Assert.That(Assert.Throws<ArgumentException>(() => _sut.Validate(Def(Node("a", "trigger.chat"), Node("b", "trigger.chat"))))!.Message, Does.Contain("only one Chat trigger"));
    }

    [Test]
    public void AScheduleWithABadSetting_IsRefusedWithTheReason_SeveralSchedulesAreFine()
    {
        Assert.DoesNotThrow(() => _sut.Validate(Def(Node("a", "trigger.schedule"), Node("b", "trigger.schedule", "{\"mode\":\"daily\",\"time\":\"07:15\"}"))));
        var ex = Assert.Throws<ArgumentException>(() => _sut.Validate(Def(Node("a", "trigger.schedule", "{\"mode\":\"daily\",\"time\":\"soon\"}"))))!;
        Assert.That(ex.Message, Does.Contain("HH:mm"));
    }
}
