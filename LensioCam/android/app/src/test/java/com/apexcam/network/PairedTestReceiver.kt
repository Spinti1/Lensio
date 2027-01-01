package com.apexcam.network

import com.google.gson.JsonParser
import java.io.DataInputStream
import java.io.File
import java.net.ServerSocket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.security.KeyStore
import java.security.MessageDigest
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import org.junit.Assert.*

internal object PairedTestReceiver {
    private const val secret = "0102030405060708090a0b0c0d0e0f10"
    private val identity by lazy {
        val dir = Files.createTempDirectory("lensio-tls-test")
        val keyFile = dir.resolve("receiver.p12")
        val password = "test-only".toCharArray()
        try {
            val process = ProcessBuilder(
                File(System.getProperty("java.home"), "bin/keytool").absolutePath,
                "-genkeypair", "-alias", "receiver", "-keyalg", "RSA", "-keysize", "2048",
                "-dname", "CN=Lensio test receiver", "-validity", "1",
                "-storetype", "PKCS12", "-keystore", keyFile.toString(), "-storepass", String(password)
            ).redirectErrorStream(true).start()
            val output = process.inputStream.bufferedReader().use { it.readText() }
            assertEquals(output, 0, process.waitFor())
            val keys = KeyStore.getInstance("PKCS12")
            Files.newInputStream(keyFile).use { keys.load(it, password) }
            val managers = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
            managers.init(keys, password)
            val context = SSLContext.getInstance("TLS")
            context.init(managers.keyManagers, null, null)
            val fingerprint = MessageDigest.getInstance("SHA-256").digest(keys.getCertificate("receiver").encoded)
            context to fingerprint.joinToString("") { "%02x".format(it.toInt() and 255) }
        } finally {
            Files.deleteIfExists(keyFile)
            Files.deleteIfExists(dir)
        }
    }

    fun pair(sender: NativeStreamSender, wrongCertificate: Boolean = false) {
        val fingerprint = if (wrongCertificate) "0".repeat(64) else identity.second
        sender.deviceIdentityJson = """{"id":"phone-a","name":"Phone A"}"""
        assertTrue(sender.pairPc("$fingerprint.$secret"))
    }

    fun handshake(listener: ServerSocket): SSLSocket {
        val raw = listener.accept()
        try {
            raw.soTimeout = 4000
            val prefix = ByteArray(4)
            DataInputStream(raw.getInputStream()).readFully(prefix)
            assertArrayEquals("LST1".toByteArray(), prefix)
            val socket = identity.first.socketFactory.createSocket(raw, "127.0.0.1", listener.localPort, true) as SSLSocket
            socket.useClientMode = false
            socket.enabledProtocols = arrayOf("TLSv1.2")
            socket.startHandshake()
            return socket
        } catch (error: Throwable) {
            raw.close()
            throw error
        }
    }

    fun accept(listener: ServerSocket): SSLSocket {
        val socket = handshake(listener)
        try {
            val input = DataInputStream(socket.inputStream)
            val header = ByteArray(8)
            input.readFully(header)
            assertArrayEquals("APCI".toByteArray(), header.copyOf(4))
            val length = ByteBuffer.wrap(header, 4, 4).order(ByteOrder.LITTLE_ENDIAN).int
            assertTrue(length in 1..4096)
            val body = ByteArray(length)
            input.readFully(body)
            val identity = JsonParser.parseString(String(body, Charsets.UTF_8)).asJsonObject
            assertEquals("phone-a", identity.get("id").asString)
            assertEquals("Phone A", identity.get("name").asString)
            assertEquals(secret, identity.get("pairing").asString)
            socket.outputStream.write(1)
            return socket
        } catch (error: Throwable) {
            socket.close()
            throw error
        }
    }
}
