using System;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// Who may send Alarm Tools the messages it acts on: only the Event Server's plugins.
    ///
    /// Any program signed in to XProtect can put a message on its message bus, and the sender a receiver is told
    /// about is whatever the sending program said. What can be trusted is the endpoint XProtect's message server
    /// stamps on each message (Message.ExternalMessageSourceEndPoint), which it sets to the real sender even when
    /// the program set it itself. The Event Server hosts the message server, so its plugins' messages carry the
    /// message server's own endpoint (MessageCommunication.ServerEndPointFQID); a Smart Client's or any other
    /// client's carry their own. Checked on a 2026 R1 site.
    /// </summary>
    public static class MessageOrigin
    {
        /// <summary>The message was stamped as coming from the message server itself, that is, from the Event Server.</summary>
        public static bool IsEventServer(Guid stampedSource, Guid messageServer) =>
            stampedSource != Guid.Empty && messageServer != Guid.Empty && stampedSource == messageServer;
    }
}
