package com.apexcam.network

import org.junit.Assert.*
import org.junit.Test
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.atomic.AtomicLong

class StreamingLifecycleTest {
    @Test fun queuedCodecCommandsCarryTheirOriginalConnectionGeneration(){
        val sender=NativeStreamSender {System.nanoTime()/1_000_000}
        val commands=java.util.concurrent.LinkedBlockingQueue<Pair<String,Long>>()
        sender.onCommandReceived={command,generation->commands.offer(command to generation)}
        ServerSocket(0).use {server->
            server.soTimeout=3000
            try{
                PairedTestReceiver.pair(sender)
                sender.connect("127.0.0.1",server.localPort)
                PairedTestReceiver.accept(server).use {first->
                    awaitCondition {sender.isConnected}
                    first.getOutputStream().write("{\"videoCodec\":\"jpeg\"}\n".toByteArray())
                    val old=commands.poll(3,java.util.concurrent.TimeUnit.SECONDS)!!
                    assertEquals(sender.connectionGeneration,old.second)
                    sender.connect("127.0.0.1",server.localPort,true)
                    PairedTestReceiver.accept(server).use {second->
                        awaitCondition {sender.isConnected}
                        second.getOutputStream().write("{\"videoCodec\":\"h264\"}\n".toByteArray())
                        val current=commands.poll(3,java.util.concurrent.TimeUnit.SECONDS)!!
                        assertNotEquals("Queued old JPEG command must be rejected by the service",sender.connectionGeneration,old.second)
                        assertEquals(sender.connectionGeneration,current.second)
                    }
                }
            }finally{sender.close()}
        }
    }
    private fun awaitCondition(condition: () -> Boolean) {
        val deadline = System.nanoTime() + 5_000_000_000L
        while (!condition() && System.nanoTime() < deadline) Thread.sleep(10)
        assertTrue("Timed out waiting for lifecycle state", condition())
    }

    @Test fun identityIsSentExactlyOnceBeforeFramesOnEachConnection() {
        ServerSocket(0).use { listener ->
            listener.soTimeout=3000
            val sender=NativeStreamSender { System.nanoTime()/1_000_000 }
            PairedTestReceiver.pair(sender)
            try {
                repeat(3) {
                    sender.connect("127.0.0.1",listener.localPort,force=true)
                    PairedTestReceiver.accept(listener).use { socket ->
                        awaitCondition {sender.isConnected}
                        assertEquals(0,socket.inputStream.available())
                    }
                }
            } finally {sender.close()}
        }
    }

    @Test fun repeatedReconnectDoesNotLetOldReadersDisconnectNewSocket() {
        ServerSocket(0).use { listener ->
            listener.soTimeout = 3000
            val sender = NativeStreamSender { System.nanoTime() / 1_000_000 }
            var previous: Socket? = null
            try {
                PairedTestReceiver.pair(sender)
                repeat(15) {
                    sender.connect("127.0.0.1", listener.localPort, force = true)
                    val current = PairedTestReceiver.accept(listener)
                    current.soTimeout = 3000
                    awaitCondition { sender.isConnected }
                    previous?.let { old ->
                        assertEquals("Superseded socket must close", -1, old.getInputStream().read())
                        old.close()
                    }
                    Thread.sleep(10)
                    assertTrue("Stale command reader disconnected new session", sender.isConnected)
                    previous = current
                }
                sender.close()
                assertEquals(-1, previous!!.getInputStream().read())
                assertFalse(sender.isConnected)
                sender.connect("127.0.0.1", listener.localPort)
                assertFalse(sender.isConnected)
            } finally { sender.close(); previous?.close() }
        }
        awaitCondition { Thread.getAllStackTraces().keys.none { it.isAlive && it.name in setOf("Lensio-connect", "Lensio-commands", "Lensio-encoder") } }
    }

    @Test fun stalledStreamWatchdogClosesSocketAndCanReconnect() {
        val time = AtomicLong(1000)
        val sender = NativeStreamSender { time.get() }
        PairedTestReceiver.pair(sender)
        ServerSocket(0).use { listener ->
            listener.soTimeout = 3000
            try {
                sender.connect("127.0.0.1", listener.localPort)
                PairedTestReceiver.accept(listener).use { client ->
                    client.soTimeout = 3000
                    awaitCondition { sender.isConnected }
                    time.addAndGet(5000)
                    sender.checkHealth()
                    assertTrue("Allow CameraX recovery without reconnect churn", sender.isConnected)
                    time.addAndGet(7001)
                    sender.checkHealth()
                    assertFalse(sender.isConnected)
                    assertEquals(-1, client.getInputStream().read())
                }
                sender.connect("127.0.0.1", listener.localPort)
                PairedTestReceiver.accept(listener).use {
                    awaitCondition { sender.isConnected }
                    assertTrue(sender.isConnected)
                }
            } finally { sender.close() }
        }
    }

    @Test fun unexpectedPcCertificateAbortsBeforeHello() {
        ServerSocket(0).use { listener ->
            listener.soTimeout = 4000
            val sender = NativeStreamSender { System.nanoTime()/1_000_000 }
            try {
                PairedTestReceiver.pair(sender, wrongCertificate = true)
                sender.connect("127.0.0.1",listener.localPort)
                assertThrows(java.io.IOException::class.java) {
                    PairedTestReceiver.handshake(listener).use { assertEquals(-1,it.inputStream.read()) }
                }
                assertFalse(sender.isConnected)
            } finally { sender.close() }
        }
    }

    @Test fun clientDoesNotDialWithoutPairing() {
        ServerSocket(0).use { listener ->
            listener.soTimeout = 300
            val sender = NativeStreamSender { System.nanoTime()/1_000_000 }
            try {
                assertFalse(sender.pairPc("not a pairing code"))
                sender.connect("127.0.0.1",listener.localPort)
                assertThrows(java.net.SocketTimeoutException::class.java) { listener.accept() }
                assertFalse(sender.isConnected)
            } finally { sender.close() }
        }
    }
}
