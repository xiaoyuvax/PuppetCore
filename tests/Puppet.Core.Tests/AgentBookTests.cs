using System;
using System.Linq;
using Puppet.Core;
using Xunit;

namespace Puppet.Core.Tests
{
    [Collection("agent-book")]
    public class AgentBookTests
    {
        [Fact]
        public void Leave_keeps_only_the_farewell_and_drops_registration()
        {
            string id = "T-" + Guid.NewGuid().ToString("N");
            AgentBook.Heartbeat(id, "test", "first", 0, "unit", message: "hello");
            AgentBook.Heartbeat(id, "test", "second", 0, "unit", message: "working");
            Assert.Equal(2, AgentBook.GetChat(from: id).Count);

            AgentBook.Leave(id, "bye");

            var chat = AgentBook.GetChat(from: id);
            Assert.Single(chat);
            Assert.Equal("bye", chat[0].Text);
            Assert.DoesNotContain(AgentBook.GetAll(includeStale: true), a => a.Id == id);
        }

        [Fact]
        public void Heartbeat_keeps_only_the_latest_tool_steps()
        {
            string id = "T-" + Guid.NewGuid().ToString("N");
            for (int i = 1; i <= 15; i++)
                AgentBook.Heartbeat(id, "worker 会话 · D:\\w", "doing", 0, "unit", step: "step" + i);

            var info = AgentBook.GetAll(includeStale: true).Single(a => a.Id == id);
            Assert.Equal(12, info.Steps.Count);
            Assert.EndsWith(" step4", info.Steps[0]);
            Assert.EndsWith(" step15", info.Steps[^1]);
            Assert.Matches(@"^\d{2}:\d{2}:\d{2} step4$", info.Steps[0]);
            AgentBook.Release(id);
        }

        [Fact]
        public void Empty_purpose_does_not_erase_the_registered_one()
        {
            // 会话登记（Created/Opening）写一次 purpose；之后每次工具步骤心跳只带 id/step，
            // 若把空串当成新值写回，留言板上就再也认不出这是哪个工作区的会话（私信/同伴判断全失效）
            string id = "T-" + Guid.NewGuid().ToString("N");
            AgentBook.Heartbeat(id, "Loop 会话 · D:\\ws", "", 60, "unit");
            AgentBook.Heartbeat(id, "", "", 60, "unit", step: "step1");
            AgentBook.Heartbeat(id, null, null, 60, "unit", step: "step2");

            var info = AgentBook.GetAll(includeStale: true).Single(a => a.Id == id);
            Assert.Equal("Loop 会话 · D:\\ws", info.Purpose);
            AgentBook.Release(id);
        }

        [Fact]
        public void Status_message_is_one_entry_updated_in_place()
        {
            string id = "T-" + Guid.NewGuid().ToString("N");
            AgentBook.AppendStatus(id, "Worker · D:\\w · model", reset: true);
            AgentBook.AppendStatus(id, "标题：改界面");
            AgentBook.AppendStatus(id, "标题：改界面");
            AgentBook.AppendStatus(id, "轮次结束（正常）");

            var status = Assert.Single(AgentBook.GetChat(from: id));
            Assert.True(status.Status);
            Assert.Equal("Worker · D:\\w · model\n标题：改界面\n轮次结束（正常）", status.Text);
            Assert.Equal(status.Text, AgentBook.StatusOf(id));

            AgentBook.AppendStatus(id, "Worker · D:\\w2 · model", reset: true);
            Assert.Equal("Worker · D:\\w2 · model", Assert.Single(AgentBook.GetChat(from: id)).Text);
        }

        [Fact]
        public void TouchStatus_refreshes_time_without_touching_text()
        {
            string id = "T-" + Guid.NewGuid().ToString("N");
            AgentBook.AppendStatus(id, "Worker · D:\\w", reset: true);
            var status = Assert.Single(AgentBook.GetChat(from: id));
            string text = status.Text;
            DateTime before = status.At;

            System.Threading.Thread.Sleep(50);
            Assert.True(AgentBook.TouchStatus(id));

            var after = Assert.Single(AgentBook.GetChat(from: id));
            Assert.Equal(text, after.Text);
            Assert.True(after.At > before);
            Assert.False(AgentBook.TouchStatus(id + "-none"));
        }

        [Fact]
        public void Prune_drops_messages_and_registrations_older_than_retention()
        {
            string id = "T-" + Guid.NewGuid().ToString("N");
            AgentBook.Heartbeat(id, "worker 会话 · D:\\w", "doing", 0, "unit", message: "hello");

            AgentBook.Prune(DateTime.Now + AgentBook.Retention + TimeSpan.FromMinutes(1));

            Assert.Empty(AgentBook.GetChat(from: id));
            Assert.DoesNotContain(AgentBook.GetAll(includeStale: true), a => a.Id == id);
        }
    }
}
