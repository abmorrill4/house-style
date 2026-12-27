using System.Net;
using FlareAI.Core.Llm;
using Xunit;

namespace FlareAI.Core.Tests
{
    public sealed class DroppedConnectionTests
    {
        // A reset can reach the client before or after it has read the response headers. Both are a dropped connection.
        [Theory]
        [InlineData(WebExceptionStatus.ReceiveFailure)]
        [InlineData(WebExceptionStatus.ConnectionClosed)]
        public void AConnectionClosedBeforeTheAnswer_SaysItDropped(WebExceptionStatus status)
        {
            var error = LlmErrors.FromNetwork(new WebException("The underlying connection was closed.", status), true, "http://127.0.0.1:1");
            Assert.Equal(LlmFailure.Network, error.Failure);
            Assert.Equal("The connection to the gateway at http://127.0.0.1:1 dropped before the answer finished. Check your network or VPN and try again.", error.Message);
        }
    }
}
