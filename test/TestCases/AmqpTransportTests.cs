namespace Test.Microsoft.Azure.Amqp
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Net;
    using System.Net.Sockets;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using System.Security.Authentication;
    using System.Threading;
    using global::Microsoft.Azure.Amqp;
    using global::Microsoft.Azure.Amqp.Transport;
    using Xunit;

    [Trait("Category", TestCategory.Current)]
    public class AmqpTransportTests
    {
        const int TestBytes = 1024;
        const int Iterations = 2;
        const int TestMaxNumber = 9999;

        [Fact]
        public void FrameBufferReaderContainsCallbackExceptionTest()
        {
            var failure = new InvalidOperationException("Receive failed.");
            var handler = new FrameReaderHandler { ReceiveException = failure };
            var transport = new FrameReaderTransport();
            var reader = new AsyncIO.FrameBufferReader(handler, transport, 512);

            reader.ReadFrame();
            transport.CompleteRead(new byte[] { 0, 0, 0, 8 });
            transport.CompleteRead(new byte[] { 2, 0, 0, 0 });

            Assert.Same(failure, handler.Fault);
            Assert.Null(handler.Frame);
            Assert.Equal(2, transport.ReadCount);
        }

        [Theory]
        [InlineData(7)]
        [InlineData(513)]
        [InlineData(8)]
        public void FrameBufferReaderValidatesFrameSizeTest(int size)
        {
            var handler = new FrameReaderHandler();
            var transport = new FrameReaderTransport();
            var reader = new AsyncIO.FrameBufferReader(handler, transport, 512);
            byte[] prefix = { 0, 0, (byte)(size >> 8), (byte)size };

            reader.ReadFrame();
            transport.CompleteRead(prefix);

            if (size == 8)
            {
                transport.CompleteRead(new byte[] { 2, 0, 0, 0 });
                Assert.Null(handler.Fault);
                Assert.Equal(new byte[] { 0, 0, 0, 8, 2, 0, 0, 0 }, handler.Frame);
                Assert.Equal(2, transport.ReadCount);
            }
            else
            {
                Assert.Equal(AmqpErrorCode.FramingError, Assert.IsType<AmqpException>(handler.Fault).Error.Condition);
                Assert.Null(handler.Frame);
                Assert.Equal(1, transport.ReadCount);
            }
        }

        [Fact]
        public void TcpTransportTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            var client = AmqpUtils.GetTcpSettings(localHost, port, true);
            var server = AmqpUtils.GetTcpSettings(localHost, port, false);
            this.RunTransportTest("TcpTransportTest", localHost, port, client, server);
        }

        [Fact]
        public void TcpTransportClientDynamicBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            var client = AmqpUtils.GetTcpSettings(localHost, port, true);
            var server = AmqpUtils.GetTcpSettings(localHost, port, false);
            client.SendBufferSize = client.ReceiveBufferSize = 0;
            this.RunTransportTest("TcpTransportClientDynamicBufferTest", localHost, port, client, server);
        }

        [Fact]
        public void TcpTransportClientFixedBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            var client = AmqpUtils.GetTcpSettings(localHost, port, true);
            var server = AmqpUtils.GetTcpSettings(localHost, port, false);
            client.SendBufferSize = client.ReceiveBufferSize = 16 * 1024;
            this.RunTransportTest("TcpTransportClientFixedBufferTest", localHost, port, client, server);
        }

        [Fact]
        public void TcpTransportServerDynamicBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            var client = AmqpUtils.GetTcpSettings(localHost, port, true);
            var server = AmqpUtils.GetTcpSettings(localHost, port, false);
            server.SendBufferSize = server.ReceiveBufferSize = 0;
            this.RunTransportTest("TcpTransportClientFixedBufferTest", localHost, port, client, server);
        }

        [Fact]
        public void TcpTransportServerPooledBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            ByteBuffer.InitBufferManagers(1024 * 1024);
            try
            {
                var client = AmqpUtils.GetTcpSettings(localHost, port, true);
                var server = AmqpUtils.GetTcpSettings(localHost, port, false);
                this.RunTransportTest("TcpTransportServerPooledBufferTest", localHost, port, client, server);
            }
            finally
            {
                typeof(ByteBuffer).GetField("TransportBufferManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
            }
        }

        [Fact]
        public void TcpTransportServerDynamicPooledBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            ByteBuffer.InitBufferManagers(1024 * 1024);
            try
            {
                var client = AmqpUtils.GetTcpSettings(localHost, port, true);
                var server = AmqpUtils.GetTcpSettings(localHost, port, false);
                server.SendBufferSize = server.ReceiveBufferSize = 0;
                this.RunTransportTest("TcpTransportServerDynamicPooledBufferTest", localHost, port, client, server);
            }
            finally
            {
                typeof(ByteBuffer).GetField("TransportBufferManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
            }
        }

        [Fact]
        public void TcpTransportServerFixedBufferTest()
        {
            const string localHost = "localhost";
            const int port = 30888;
            var client = AmqpUtils.GetTcpSettings(localHost, port, true);
            var server = AmqpUtils.GetTcpSettings(localHost, port, false);
            server.SendBufferSize = server.ReceiveBufferSize = 16 * 1024;
            this.RunTransportTest("TcpTransportServerFixedBufferTest", localHost, port, client, server);
        }

        [Fact]
        public void TlsProtocolsTest()
        {
            var protocols = new List<SslProtocols?> { null, SslProtocols.Tls, SslProtocols.Tls11, SslProtocols.Tls12 };
#if NET471_OR_GREATER || NETCOREAPP
            protocols.Add(SslProtocols.None);
#endif
#if NET48_OR_GREATER || NET5_0_OR_GREATER
            protocols.Add(SslProtocols.Tls13);
#endif

            foreach (var protocol in protocols)
            {
                Debug.WriteLine($"Tls Test: protocol={protocol}");
                try
                {
                    this.RunTlsTransportTest(protocol, protocol);
                }
                catch (Exception ex)
                {
                    if (protocol == SslProtocols.Tls || protocol == SslProtocols.Tls11)
                    {
                        var win32Exp = ex as Win32Exception ?? ex.InnerException as Win32Exception;
                        if (win32Exp != null && win32Exp.Message.Contains("do not possess a common algorithm"))
                        {
                            // Old protocol could be disabled system wide.
                            return;
                        }
                    }

                    throw;
                }
            }
        }

#if NET452 || NET462
        [Fact]
        public void TlsProtocolsNoFallbackForUserProtocolClientTest()
        {
            try
            {
                this.RunTlsTransportTest(null, SslProtocols.None);
            }
            catch (ArgumentException ae)
            {
                Assert.Equal("sslProtocolType", ae.ParamName);
            }
        }

        [Fact]
        public void TlsProtocolsNoFallbackForUserProtocolListenerTest()
        {
            try
            {
                this.RunTlsTransportTest(SslProtocols.None, null);
            }
            catch (SocketException se)
            {
                Assert.True(SocketError.ConnectionReset == se.SocketErrorCode ||
                    SocketError.ConnectionAborted == se.SocketErrorCode);
            }
        }
#endif

        [Fact]
        public void ConnectTimeoutTest()
        {
            const int port = 30888;
            IPAddress address = IPAddress.Loopback;
            // Creat a listener socket but do not listen on it
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            socket.Bind(new IPEndPoint(address, port));

            try
            {
                var tcp = new TcpTransportSettings() { Host = "localhost", Port = port };
                var amqp = new AmqpSettings();
                amqp.TransportProviders.Add(new AmqpTransportProvider());
                var initiator = new AmqpTransportInitiator(amqp, tcp);
                var task = initiator.ConnectTaskAsync(TimeSpan.FromSeconds(1));
                Assert.False(task.IsCompleted);

                Thread.Sleep(2000);
                Assert.True(task.IsFaulted);
                Assert.NotNull(task.Exception);

                var ex = task.Exception.GetBaseException();
                Assert.NotNull(ex);
                Assert.Equal(typeof(SocketException).FullName, ex.GetType().FullName);
                var socketException = ex as SocketException;
                Assert.Equal(SocketError.TimedOut, (SocketError)socketException.ErrorCode);
            }
            finally
            {
                socket.Dispose();
            }
        }

        void RunTransportTest(string test, string host, int port, TransportSettings client, TransportSettings server)
        {
            Debug.WriteLine($"Test '{test}' start.");

            TransportTestContext context = new TransportTestContext()
            {
                MaxNumber = TestMaxNumber,
                Client = client,
                Server = server,
                ServerReady = new ManualResetEvent(false),
            };

            Thread listenerThread = new Thread(new ParameterizedThreadStart(ListenerThread));
            listenerThread.Start(context);

            Thread initiatorThread = new Thread(new ParameterizedThreadStart(InitiatorThread));
            initiatorThread.Start(context);

            listenerThread.Join();
            initiatorThread.Join();

            Debug.WriteLine($"Test '{test}' end.");
            Assert.True(context.Success, context.Exception?.ToString());
        }

        void RunTlsTransportTest(SslProtocols? listenerProtocols, SslProtocols? clientProtocols)
        {
            const string localHost = "localhost";
            const int port = 15671;
            var listenerSettings = new TlsTransportSettings(new TcpTransportSettings { Host = localHost, Port = port }, false);
            listenerSettings.Certificate = AmqpUtils.GetCertificate(localHost);
            if (listenerProtocols != null)
            {
                listenerSettings.Protocols = listenerProtocols.Value;
            }
            var listener = listenerSettings.CreateListener();
            listener.Open();

            listener.Listen((t, a) => a.Transport.Close());

            try
            {
                var clientSettings = new TlsTransportSettings(new TcpTransportSettings { Host = localHost, Port = port }, true);
                clientSettings.TargetHost = localHost;
                clientSettings.CertificateValidationCallback = (a, b, c, d) => true;
                if (clientProtocols != null)
                {
                    clientSettings.Protocols = clientProtocols.Value;
                }
                var client = clientSettings.CreateInitiator();
                var connected = new ManualResetEvent(false);
                var args = new TransportAsyncCallbackArgs { CompletedCallback = a => connected.Set() };
                bool pending = client.ConnectAsync(TimeSpan.FromSeconds(30), args);
                if (!pending)
                {
                    connected.Set();
                }

                Assert.True(connected.WaitOne(5000), "Client transport not done in time");
                if (args.Exception != null)
                {
                    ExceptionDispatchInfo.Capture(args.Exception).Throw();
                }
                Assert.True(args.Transport != null, "Client transport null");

                args.Transport.Close();
            }
            finally
            {
                listener.Close();
            }
        }

        static TransportBase AcceptServerTransport(TransportTestContext testContext)
        {
            ManualResetEvent complete = new ManualResetEvent(false);
            int closed = 0;
            TransportBase transport = null;

            Action<TransportListener, TransportAsyncCallbackArgs> onTransport = (l, a) =>
            {
                if (a.Exception != null)
                {
                    Debug.WriteLine(a.Exception.Message);
                    testContext.Exception = a.Exception;
                }
                else
                {
                    Debug.WriteLine("Listener accepted a transport.");
                    transport = a.Transport;
                }

                if (Interlocked.Exchange(ref closed, 1) == 0)
                {
                    complete.Set();
                }
            };

            TransportListener listener = testContext.Server.CreateListener();
            listener.Listen(onTransport);
            testContext.ServerReady.Set();
            Debug.WriteLine("Listeners are waiting for connections...");

            complete.WaitOne();
            complete.Dispose();

            listener.Close();
            Debug.WriteLine("Listeners Closed.");

            return transport;
        }

        static TransportBase EstablistClientTransport(TransportTestContext testContext)
        {
            testContext.ServerReady.WaitOne();
            testContext.ServerReady.Dispose();

            ManualResetEvent complete = new ManualResetEvent(false);
            TransportBase transport = null;

            Action<TransportAsyncCallbackArgs> onTransport = (a) =>
            {
                if (a.Exception != null)
                {
                    Debug.WriteLine(a.Exception.Message);
                    testContext.Exception = a.Exception;
                }
                else
                {
                    Debug.WriteLine("Initiator established a transport.");
                    testContext.Exception = null;
                    transport = a.Transport;
                }

                complete.Set();
            };

            TransportInitiator initiator = testContext.Client.CreateInitiator();
            Debug.WriteLine("Initiator is connecting to the server...");
            TransportAsyncCallbackArgs args = new TransportAsyncCallbackArgs();
            args.CompletedCallback = onTransport;
            if (!initiator.ConnectAsync(TimeSpan.FromSeconds(6), args))
            {
                onTransport(args);
            }

            complete.WaitOne();
            complete.Dispose();

            return transport;
        }

        static void ListenerThread(object state)
        {
            new TransportTestHelper().RunServerTest((TransportTestContext)state);
            Debug.WriteLine("ListenerThread done.");
        }

        static void InitiatorThread(object state)
        {
            new TransportTestHelper().RunClientTest((TransportTestContext)state);
            Debug.WriteLine("InitiatorThread done.");
        }

        sealed class FrameReaderTransport : TransportBase
        {
            TransportAsyncCallbackArgs pendingRead;

            public FrameReaderTransport() : base("frame-reader-test") { }

            public int ReadCount { get; private set; }

            public override string LocalEndPoint { get { return "local"; } }

            public override string RemoteEndPoint { get { return "remote"; } }

            public override bool ReadAsync(TransportAsyncCallbackArgs args)
            {
                this.ReadCount++;
                this.pendingRead = args;
                return true;
            }

            public void CompleteRead(byte[] bytes)
            {
                TransportAsyncCallbackArgs args = this.pendingRead;
                Assert.NotNull(args);
                this.pendingRead = null;
                Assert.Equal(args.Count, bytes.Length);
                Buffer.BlockCopy(bytes, 0, args.Buffer, args.Offset, bytes.Length);
                args.BytesTransfered = bytes.Length;
                args.CompletedSynchronously = false;
                args.CompletedCallback(args);
            }

            public override bool WriteAsync(TransportAsyncCallbackArgs args) { throw new NotSupportedException(); }

            public override void SetMonitor(ITransportMonitor usageMeter) { }

            protected override bool CloseInternal() { return true; }

            protected override void AbortInternal() { }
        }

        sealed class FrameReaderHandler : IIoHandler
        {
            public Exception ReceiveException;
            public Exception Fault;
            public byte[] Frame;

            public void OnReceiveBuffer(ByteBuffer buffer)
            {
                using (buffer)
                {
                    if (this.ReceiveException != null)
                    {
                        throw this.ReceiveException;
                    }

                    this.Frame = new byte[buffer.Length];
                    Buffer.BlockCopy(buffer.Buffer, buffer.Offset, this.Frame, 0, buffer.Length);
                }
            }

            public void OnIoFault(Exception exception) { this.Fault = exception; }

            public void OnIoEvent(IoEvent ioEvent, long queueSize) { }
        }

        class TransportTestContext
        {
            public int MaxNumber { get; set; }
            public Exception Exception { get; set; }
            public bool Success { get { return Exception == null; } }
            public TransportSettings Client { get; set; }
            public TransportSettings Server { get; set; }
            public ManualResetEvent ServerReady { get; set; }
        }

        class TransportTestHelper
        {
            TransportBase transport;
            TransportTestContext testContext;

            public TransportTestHelper()
            {
            }

            public void RunServerTest(TransportTestContext testContext)
            {
                this.testContext = testContext;

                try
                {
                    this.transport = AcceptServerTransport(testContext);
                    if (!testContext.Success)
                    {
                        return;
                    }

                    int expect = 1;
                    while (expect > 0)
                    {
                        int num = this.Read();
                        if (num == 0)
                        {
                            if (expect < this.testContext.MaxNumber)
                            {
                                this.testContext.Exception = new Exception(string.Format("Got eof before finishing all numbers (expect={0})", expect));
                            }

                            break;
                        }
                        else if (num != expect)
                        {
                            this.testContext.Exception = new Exception(string.Format("Expect {0} but got {1}", expect, num));
                            break;
                        }

                        this.Write(expect * 2);
                        ++expect;
                    }
                }
                catch (Exception exception)
                {
                    this.testContext.Exception = exception;
                }

                this.transport?.Close();
                Debug.WriteLine("Done server.");
            }

            public void RunClientTest(TransportTestContext testContext)
            {
                this.testContext = testContext;

                try
                {
                    this.transport = EstablistClientTransport(testContext);
                    if (!testContext.Success)
                    {
                        return;
                    }

                    for (int i = 1; i < this.testContext.MaxNumber; ++i)
                    {
                        this.Write(i);
                        int num = this.Read();
                        if (num != i * 2)
                        {
                            this.testContext.Exception = new Exception(string.Format("Wrote {0} but got {1}", i, num));
                            break;
                        }
                    }
                }
                catch(Exception exception)
                {
                    this.testContext.Exception = exception;
                }

                this.transport?.Close();
                Debug.WriteLine("Done client.");
            }

            void Write(int number)
            {
                byte[] buffer = BitConverter.GetBytes(number);
                ManualResetEvent writeComplete = new ManualResetEvent(false);

                TransportAsyncCallbackArgs args = new TransportAsyncCallbackArgs();
                args.SetBuffer(buffer, 0, buffer.Length);
                args.CompletedCallback = (o) => { writeComplete.Set(); };
                this.transport.WriteAsync(args);
                if (!args.CompletedSynchronously)
                {
                    writeComplete.WaitOne();
                }

                if (args.Exception != null)
                {
                    throw args.Exception;
                }
            }

            int Read()
            {
                ManualResetEvent readComplete = new ManualResetEvent(false);

                TransportAsyncCallbackArgs args = new TransportAsyncCallbackArgs();
                byte[] buffer = new byte[4];
                args.SetBuffer(buffer, 0, buffer.Length);
                args.CompletedCallback = (o) => { readComplete.Set(); };
                this.transport.ReadAsync(args);
                if (!args.CompletedSynchronously)
                {
                    readComplete.WaitOne();
                }

                if (args.Exception != null)
                {
                    throw args.Exception;
                }

                if (args.BytesTransfered == 0)
                {
                    Debug.WriteLine("Read got eof.");
                    return 0;
                }
                else
                {
                    return BitConverter.ToInt32(buffer, 0);
                }
            }
        }
    }
}
