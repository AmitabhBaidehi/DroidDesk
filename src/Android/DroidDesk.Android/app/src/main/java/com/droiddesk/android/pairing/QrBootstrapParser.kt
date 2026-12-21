package com.droiddesk.android.pairing

import org.json.JSONObject

data class QrPairingBootstrap(
    val targetDeviceId: String,
    val targetDeviceName: String,
    val challengeToken: String,
    val expiresAtUtc: String,
    val serverBaseUrl: String
)

object QrBootstrapParser {
    fun parse(rawJson: String): Result<QrPairingBootstrap> = runCatching {
        val json = JSONObject(rawJson)
        val targetDeviceId = json.getString("targetDeviceId").takeIf { it.isNotBlank() }
            ?: error("Missing targetDeviceId")
        val targetDeviceName = json.getString("targetDeviceName").takeIf { it.isNotBlank() }
            ?: error("Missing targetDeviceName")
        val challengeToken = json.getString("challengeToken").takeIf { it.length >= 16 }
            ?: error("Invalid challengeToken")
        val expiresAtUtc = json.getString("expiresAtUtc").takeIf { it.isNotBlank() }
            ?: error("Missing expiresAtUtc")
        val serverBaseUrl = json.getString("serverBaseUrl").takeIf { it.startsWith("https://") }
            ?: error("serverBaseUrl must use HTTPS")

        QrPairingBootstrap(
            targetDeviceId = targetDeviceId,
            targetDeviceName = targetDeviceName,
            challengeToken = challengeToken,
            expiresAtUtc = expiresAtUtc,
            serverBaseUrl = serverBaseUrl
        )
    }
}
