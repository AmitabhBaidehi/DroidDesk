package com.droiddesk.android.security

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.PublicKey
import java.security.Signature

/**
 * Manages the Android device's asymmetric ECDSA P-256 identity keypair inside Android Keystore.
 * Private keys never leave hardware-backed Keystore storage.
 */
interface DeviceIdentityKeyStore {
    fun getOrCreatePublicKey(alias: String): PublicKey
    fun getPublicKeyBase64(alias: String): String
    fun signData(alias: String, data: ByteArray): ByteArray
    fun hasKey(alias: String): Boolean
    fun deleteKey(alias: String)
}

class AndroidKeystoreIdentityManager : DeviceIdentityKeyStore {
    private val keyStore: KeyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }

    override fun hasKey(alias: String): Boolean = keyStore.containsAlias(alias)

    override fun getOrCreatePublicKey(alias: String): PublicKey {
        if (!hasKey(alias)) {
            generateKeyPair(alias)
        }
        return keyStore.getCertificate(alias).publicKey
    }

    override fun getPublicKeyBase64(alias: String): String {
        val pubKey = getOrCreatePublicKey(alias)
        return Base64.encodeToString(pubKey.encoded, Base64.NO_WRAP)
    }

    override fun signData(alias: String, data: ByteArray): ByteArray {
        if (!hasKey(alias)) {
            generateKeyPair(alias)
        }
        return try {
            val privateKey = keyStore.getKey(alias, null) as PrivateKey
            Signature.getInstance(SIGNATURE_ALGORITHM).apply {
                initSign(privateKey)
                update(data)
            }.sign()
        } catch (ex: KeyPermanentlyInvalidatedException) {
            deleteKey(alias)
            throw IllegalStateException("Device key was invalidated and has been cleared. Re-registration is required.", ex)
        }
    }

    override fun deleteKey(alias: String) {
        if (hasKey(alias)) {
            keyStore.deleteEntry(alias)
        }
    }

    private fun generateKeyPair(alias: String) {
        val generator = KeyPairGenerator.getInstance(
            KeyProperties.KEY_ALGORITHM_EC,
            ANDROID_KEYSTORE
        )
        val spec = KeyGenParameterSpec.Builder(
            alias,
            KeyProperties.PURPOSE_SIGN or KeyProperties.PURPOSE_VERIFY
        )
            .setDigests(KeyProperties.DIGEST_SHA256)
            .build()
        generator.initialize(spec)
        generator.generateKeyPair()
    }

    companion object {
        private const val ANDROID_KEYSTORE = "AndroidKeyStore"
        private const val SIGNATURE_ALGORITHM = "SHA256withECDSA"
    }
}
