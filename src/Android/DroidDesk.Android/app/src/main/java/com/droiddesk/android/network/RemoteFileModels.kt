package com.droiddesk.android.network

import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.util.Locale

data class RemoteFileEntry(
    val name: String,
    val relativePath: String,
    val isDirectory: Boolean,
    val sizeBytes: Long,
    val lastModifiedUtc: String
)

data class RemoteDirectoryListing(
    val rootAlias: String,
    val relativePath: String,
    val entries: List<RemoteFileEntry>
)

data class RemoteFileRoots(
    val roots: List<String>,
    val maxUploadBytes: Long,
    val chunkSizeBytes: Int
)

data class RemoteFileTransferResult(
    val rootAlias: String,
    val relativePath: String,
    val sizeBytes: Long,
    val sha256Hex: String,
    val lastModifiedUtc: String
)

data class FileTransferProgress(
    val fileName: String,
    val isUpload: Boolean,
    val bytesTransferred: Long,
    val totalBytes: Long
) {
    val fraction: Float
        get() = if (totalBytes > 0L) (bytesTransferred.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f) else 0f
}

object RemoteFilePathUtils {
    fun parentRelativePath(relativePath: String): String {
        val clean = relativePath.trim().trim('/')
        val idx = clean.lastIndexOf('/')
        return if (idx <= 0) "" else clean.substring(0, idx)
    }

    fun childRelativePath(currentDir: String, name: String): String {
        val cleanDir = currentDir.trim().trim('/')
        val cleanName = name.trim().trim('/')
        return if (cleanDir.isEmpty()) cleanName else "$cleanDir/$cleanName"
    }

    /** Returns list of (label, relativePath) breadcrumb items starting from root. */
    fun buildBreadcrumbs(rootAlias: String, relativePath: String): List<Pair<String, String>> {
        val items = mutableListOf(rootAlias to "")
        val clean = relativePath.trim().trim('/')
        if (clean.isEmpty()) return items
        var acc = ""
        for (segment in clean.split('/').filter { it.isNotEmpty() }) {
            acc = if (acc.isEmpty()) segment else "$acc/$segment"
            items.add(segment to acc)
        }
        return items
    }

    fun formatFileSize(bytes: Long): String {
        if (bytes < 0L) return "0 B"
        if (bytes < 1024L) return "$bytes B"
        val kb = bytes / 1024.0
        if (kb < 1024.0) return String.format(Locale.US, "%.1f KB", kb)
        val mb = kb / 1024.0
        if (mb < 1024.0) return String.format(Locale.US, "%.1f MB", mb)
        val gb = mb / 1024.0
        return String.format(Locale.US, "%.2f GB", gb)
    }

    fun isValidEntryName(name: String): Boolean {
        val trimmed = name.trim()
        if (trimmed.isEmpty() || trimmed == "." || trimmed == "..") return false
        if (trimmed.endsWith('.') || trimmed.endsWith(' ')) return false
        val forbidden = charArrayOf('/', '\\', ':', '*', '?', '"', '<', '>', '|', '\u0000')
        return trimmed.none { it in forbidden }
    }

    fun buildUploadPathAndQuery(
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        overwrite: Boolean,
        sha256Hex: String?,
        sessionId: String?
    ): String {
        val enc = { s: String -> URLEncoder.encode(s, StandardCharsets.UTF_8.name()) }
        val params = mutableListOf(
            "rootAlias=${enc(rootAlias)}",
            "relativePath=${enc(relativePath)}",
            "overwrite=$overwrite"
        )
        if (!sha256Hex.isNullOrBlank()) {
            params.add("sha256=${enc(sha256Hex)}")
        }
        if (!sessionId.isNullOrBlank()) {
            params.add("sessionId=${enc(sessionId)}")
        }
        return "/api/v1/devices/$targetDeviceId/files/upload?${params.joinToString("&")}"
    }
}
