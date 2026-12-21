package com.droiddesk.android.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.droiddesk.android.network.CoreCpuTelemetryUiModel
import com.droiddesk.android.network.DiskTelemetryUiModel
import com.droiddesk.android.network.NetworkAdapterUiModel
import com.droiddesk.android.network.ProcessTelemetryUiModel
import com.droiddesk.android.network.TelemetryHistoryPointUiModel
import com.droiddesk.android.ui.theme.AuroraCyan
import com.droiddesk.android.ui.theme.AuroraViolet
import com.droiddesk.android.ui.theme.CobaltBlue
import com.droiddesk.android.ui.theme.StatusError
import com.droiddesk.android.ui.theme.StatusOnline
import java.util.Locale

fun formatBytes(bytes: Long): String {
    if (bytes < 1024L) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.1f KB", kb)
    val mb = kb / 1024.0
    if (mb < 1024.0) return String.format(Locale.US, "%.1f MB", mb)
    val gb = mb / 1024.0
    return String.format(Locale.US, "%.1f GB", gb)
}

fun formatRate(bytesPerSec: Double?): String {
    if (bytesPerSec == null) return "--"
    if (bytesPerSec < 1024.0) return String.format(Locale.US, "%.0f B/s", bytesPerSec)
    val kb = bytesPerSec / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.1f KB/s", kb)
    return String.format(Locale.US, "%.2f MB/s", kb / 1024.0)
}

fun formatUptime(seconds: Long): String {
    val days = seconds / 86400
    val hrs = (seconds % 86400) / 3600
    val mins = (seconds % 3600) / 60
    return when {
        days > 0 -> "${days}d ${hrs}h ${mins}m"
        hrs > 0 -> "${hrs}h ${mins}m"
        else -> "${mins}m"
    }
}

@Composable
fun TelemetryHistoryChartCard(
    points: List<TelemetryHistoryPointUiModel>,
    selectedRange: String,
    onSelectRange: (String) -> Unit
) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text("History (CPU / RAM)", style = MaterialTheme.typography.titleSmall)
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf("15m", "1h", "24h").forEach { range ->
                        FilterChip(
                            selected = selectedRange == range,
                            onClick = { onSelectRange(range) },
                            label = { Text(range, style = MaterialTheme.typography.labelSmall) }
                        )
                    }
                }
            }
            if (points.size < 2) {
                Text(
                    "Collecting history samples (${points.size} recorded)...",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            } else {
                Canvas(modifier = Modifier.fillMaxWidth().height(110.dp)) {
                    val w = size.width
                    val h = size.height
                    // Grid lines at 0%, 50%, 100%
                    listOf(0f, 0.5f, 1f).forEach { frac ->
                        drawLine(
                            color = Color.White.copy(alpha = 0.08f),
                            start = Offset(0f, h * frac),
                            end = Offset(w, h * frac),
                            strokeWidth = 1f
                        )
                    }
                    fun drawSeries(values: List<Double>, color: Color) {
                        val path = Path()
                        values.forEachIndexed { idx, v ->
                            val x = (idx.toFloat() / (values.size - 1).coerceAtLeast(1)) * w
                            val y = h - (v.coerceIn(0.0, 100.0).toFloat() / 100f) * h
                            if (idx == 0) path.moveTo(x, y) else path.lineTo(x, y)
                        }
                        drawPath(path, color = color, style = Stroke(width = 3f, cap = StrokeCap.Round))
                    }
                    drawSeries(points.map { it.avgMemoryPercent }, AuroraViolet)
                    drawSeries(points.map { it.avgCpuPercent }, CobaltBlue)
                }
                Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    Text("● CPU", style = MaterialTheme.typography.labelSmall, color = CobaltBlue)
                    Text("● RAM", style = MaterialTheme.typography.labelSmall, color = AuroraViolet)
                    Text("${points.size} buckets", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

@Composable
fun PerCoreCpuCard(cores: List<CoreCpuTelemetryUiModel>?) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("Per-Core CPU Utilization", style = MaterialTheme.typography.titleSmall)
            if (cores.isNullOrEmpty()) {
                Text(
                    "Per-core counters unavailable on current sample.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            } else {
                val rows = cores.chunked(2)
                rows.forEach { pair ->
                    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        pair.forEach { core ->
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                    Text("Core ${core.coreIndex}", style = MaterialTheme.typography.labelSmall)
                                    Text(
                                        core.usagePercent?.let { "${String.format(Locale.US, "%.1f", it)}%" } ?: "--",
                                        style = MaterialTheme.typography.labelSmall,
                                        color = CobaltBlue
                                    )
                                }
                                LinearProgressIndicator(
                                    progress = { (core.usagePercent?.div(100.0)?.toFloat() ?: 0f).coerceIn(0f, 1f) },
                                    modifier = Modifier.fillMaxWidth().height(5.dp),
                                    color = CobaltBlue
                                )
                            }
                        }
                        if (pair.size == 1) {
                            Spacer(modifier = Modifier.weight(1f))
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun DiskPartitionsCard(disks: List<DiskTelemetryUiModel>) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text("Disk Capacity", style = MaterialTheme.typography.titleSmall)
            if (disks.isEmpty()) {
                Text("No fixed drives reported.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            } else {
                disks.forEach { disk ->
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text("${disk.driveLetter} (${disk.volumeLabel} • ${disk.fileSystem})", style = MaterialTheme.typography.labelMedium)
                            Text(
                                "${String.format(Locale.US, "%.1f", disk.usagePercent)}%",
                                style = MaterialTheme.typography.labelMedium,
                                color = AuroraCyan
                            )
                        }
                        LinearProgressIndicator(
                            progress = { (disk.usagePercent / 100.0).toFloat().coerceIn(0f, 1f) },
                            modifier = Modifier.fillMaxWidth(),
                            color = AuroraCyan
                        )
                        Text(
                            "Capacity: ${formatBytes(disk.usedBytes)} used / ${formatBytes(disk.totalBytes)} total (${formatBytes(disk.freeBytes)} free)",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                        val ioText = if (disk.readBytesPerSec != null || disk.writeBytesPerSec != null) {
                            val opsTxt = if (disk.readOpsPerSec != null && disk.writeOpsPerSec != null) {
                                " • ${String.format(Locale.US, "%.0f", disk.readOpsPerSec)}/${String.format(Locale.US, "%.0f", disk.writeOpsPerSec)} IOPS"
                            } else ""
                            "Activity: R ${formatRate(disk.readBytesPerSec)} • W ${formatRate(disk.writeBytesPerSec)}$opsTxt"
                        } else {
                            "Activity: Unavailable (collecting baseline)"
                        }
                        Text(
                            ioText,
                            style = MaterialTheme.typography.labelSmall,
                            color = CobaltBlue
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun NetworkAdaptersCard(
    adapters: List<NetworkAdapterUiModel>,
    downloadRate: Double?,
    uploadRate: Double?,
    totalRx: Long,
    totalTx: Long
) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("Network", style = MaterialTheme.typography.titleSmall)
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text("↓ ${formatRate(downloadRate)}", style = MaterialTheme.typography.labelMedium, color = StatusOnline)
                Text("↑ ${formatRate(uploadRate)}", style = MaterialTheme.typography.labelMedium, color = CobaltBlue)
            }
            Text(
                "Total: ↓ ${formatBytes(totalRx)}  ↑ ${formatBytes(totalTx)}",
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant
            )
            adapters.forEach { adapter ->
                HorizontalDivider(color = MaterialTheme.colorScheme.outline.copy(alpha = 0.5f))
                Text("${adapter.name} (${adapter.status}${adapter.linkSpeedMbps?.let { " • ${it} Mbps" } ?: ""})", style = MaterialTheme.typography.labelMedium)
                if (adapter.ipv4Addresses.isNotEmpty()) {
                    Text("IPv4: ${adapter.ipv4Addresses.joinToString(", ")}", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                if (adapter.ipv6Addresses.isNotEmpty()) {
                    Text("IPv6: ${adapter.ipv6Addresses.joinToString(", ")}", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

@Composable
fun TopProcessesCard(
    processes: List<ProcessTelemetryUiModel>,
    sort: String,
    onChangeSort: (String) -> Unit
) {
    Surface(
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text("Top Processes", style = MaterialTheme.typography.titleSmall)
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilterChip(selected = sort == "memory", onClick = { onChangeSort("memory") }, label = { Text("RAM") })
                    FilterChip(selected = sort == "cpu", onClick = { onChangeSort("cpu") }, label = { Text("CPU") })
                }
            }
            if (processes.isEmpty()) {
                Text("No process snapshot available.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            } else {
                processes.take(15).forEach { p ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            "${p.processName} (${p.processId})",
                            style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                            modifier = Modifier.weight(1f)
                        )
                        val cpuTxt = p.cpuPercent?.let { String.format(Locale.US, "%.1f%%", it) } ?: "--"
                        Text(
                            "$cpuTxt  ${formatBytes(p.workingSetBytes)}",
                            style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun TelemetryStatusBanner(errorMessage: String?, isOffline: Boolean, onRetry: () -> Unit) {
    if (errorMessage.isNullOrBlank()) return
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = StatusError.copy(alpha = 0.14f),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Text(
                if (isOffline) "Agent offline — live telemetry unavailable." else errorMessage,
                style = MaterialTheme.typography.bodySmall,
                color = StatusError,
                modifier = Modifier.weight(1f)
            )
            TextButton(onClick = onRetry) { Text("Retry") }
        }
    }
}
