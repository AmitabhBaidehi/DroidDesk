package com.droiddesk.android.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.droiddesk.android.ui.components.AuroraActionTile
import com.droiddesk.android.ui.theme.AuroraViolet
import com.droiddesk.android.ui.theme.CobaltBlue
import com.droiddesk.android.ui.theme.DarkNavy950
import com.droiddesk.android.ui.theme.PureWhite
import com.droiddesk.android.ui.theme.StatusError
import com.droiddesk.android.ui.theme.StatusOnline

private data class PendingPowerConfirm(
    val action: String,
    val title: String,
    val description: String,
    val delaySeconds: Int
)

@Composable
fun PowerControlsScreen(state: MainUiState, viewModel: MainViewModel) {
    val device = state.pairedDevice
    val power = state.power
    var confirmDialog by remember { mutableStateOf<PendingPowerConfirm?>(null) }

    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        // Header card
        Surface(
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
            color = MaterialTheme.colorScheme.surface,
            modifier = Modifier.fillMaxWidth()
        ) {
            Row(
                modifier = Modifier.padding(14.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    Icon(Icons.Default.PowerSettingsNew, contentDescription = null, tint = StatusError)
                    Column {
                        Text(device?.deviceName ?: "No Workstation", style = MaterialTheme.typography.titleSmall)
                        Text(
                            if (device?.isOnline == true) "Authenticated Windows Agent • Online" else "Agent Offline",
                            style = MaterialTheme.typography.bodySmall,
                            color = if (device?.isOnline == true) StatusOnline else StatusError
                        )
                    }
                }
            }
        }

        // Scheduled countdown banner
        if (power.scheduledAction != null && (power.countdownSeconds ?: 0) > 0) {
            Surface(
                shape = RoundedCornerShape(12.dp),
                border = BorderStroke(1.dp, StatusError),
                color = StatusError.copy(alpha = 0.14f),
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            "Scheduled ${power.scheduledAction} in ${power.countdownSeconds}s",
                            style = MaterialTheme.typography.labelLarge,
                            color = StatusError
                        )
                        Text(
                            "Tap Cancel to abort on Windows immediately.",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                    Button(
                        onClick = { viewModel.triggerPowerAction("cancel_shutdown", delaySeconds = 0, confirmed = true) },
                        enabled = !power.isBusy,
                        colors = ButtonDefaults.buttonColors(containerColor = StatusError)
                    ) {
                        Text("Cancel")
                    }
                }
            }
        }

        // Busy indicator
        if (power.isBusy) {
            Surface(
                shape = RoundedCornerShape(12.dp),
                color = MaterialTheme.colorScheme.surfaceVariant,
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    CircularProgressIndicator(modifier = Modifier.size(18.dp), strokeWidth = 2.dp, color = CobaltBlue)
                    Text("Sending ${power.activeAction ?: "power"} request...", style = MaterialTheme.typography.labelMedium)
                }
            }
        }

        // Error banner
        power.errorMessage?.let { err ->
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
                    Text(err, style = MaterialTheme.typography.bodySmall, color = StatusError, modifier = Modifier.weight(1f))
                    TextButton(onClick = { viewModel.clearPowerMessages() }) { Text("Dismiss") }
                }
            }
        }

        // Last operation result card
        power.lastResult?.let { res ->
            val ok = res.status in setOf("Completed", "Accepted", "Scheduled", "Cancelled", "ExecutionInitiated")
            Surface(
                shape = RoundedCornerShape(14.dp),
                border = BorderStroke(1.dp, if (ok) StatusOnline else StatusError),
                color = DarkNavy950,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(
                        "${res.action} • ${res.status}",
                        style = MaterialTheme.typography.labelLarge,
                        color = if (ok) StatusOnline else StatusError
                    )
                    if (res.message.isNotBlank()) {
                        Text(res.message, style = MaterialTheme.typography.bodySmall, color = PureWhite)
                    }
                    if (res.updatedAtUtc.isNotBlank()) {
                        Text(
                            "Updated: ${res.updatedAtUtc.take(19).replace('T', ' ')} UTC",
                            style = MaterialTheme.typography.labelSmall,
                            color = PureWhite.copy(alpha = 0.55f)
                        )
                    }
                }
            }
        }

        // Action tiles
        AuroraActionTile(
            title = "Lock Workstation",
            icon = Icons.Default.Lock,
            accentColor = CobaltBlue,
            onClick = { if (!power.isBusy) viewModel.triggerPowerAction("lock", delaySeconds = 0, confirmed = true) },
            modifier = Modifier.fillMaxWidth()
        )
        AuroraActionTile(
            title = "Sleep",
            icon = Icons.Default.Bedtime,
            accentColor = AuroraViolet,
            onClick = {
                if (!power.isBusy) {
                    confirmDialog = PendingPowerConfirm(
                        action = "sleep",
                        title = "Put PC to Sleep?",
                        description = "This will suspend ${device?.deviceName ?: "the paired Windows PC"} if supported by hardware/policy.",
                        delaySeconds = 0
                    )
                }
            },
            modifier = Modifier.fillMaxWidth()
        )
        AuroraActionTile(
            title = "Restart (30s countdown)",
            icon = Icons.Default.RestartAlt,
            accentColor = StatusError,
            onClick = {
                if (!power.isBusy) {
                    confirmDialog = PendingPowerConfirm(
                        action = "restart",
                        title = "Schedule Restart?",
                        description = "Schedules a graceful restart in 30 seconds on ${device?.deviceName ?: "the paired PC"}. You can cancel before the countdown ends.",
                        delaySeconds = 30
                    )
                }
            },
            modifier = Modifier.fillMaxWidth()
        )
        AuroraActionTile(
            title = "Shutdown (30s countdown)",
            icon = Icons.Default.PowerSettingsNew,
            accentColor = StatusError,
            onClick = {
                if (!power.isBusy) {
                    confirmDialog = PendingPowerConfirm(
                        action = "shutdown",
                        title = "Schedule Shutdown?",
                        description = "Schedules a graceful shutdown in 30 seconds on ${device?.deviceName ?: "the paired PC"}. You can cancel before the countdown ends.",
                        delaySeconds = 30
                    )
                }
            },
            modifier = Modifier.fillMaxWidth()
        )
        OutlinedButton(
            onClick = { viewModel.triggerPowerAction("cancel_shutdown", delaySeconds = 0, confirmed = true) },
            enabled = !power.isBusy,
            modifier = Modifier.fillMaxWidth().height(48.dp)
        ) {
            Text("Cancel Scheduled Shutdown")
        }
    }

    confirmDialog?.let { pending ->
        AlertDialog(
            onDismissRequest = { confirmDialog = null },
            title = { Text(pending.title) },
            text = { Text(pending.description) },
            confirmButton = {
                Button(
                    onClick = {
                        confirmDialog = null
                        viewModel.triggerPowerAction(pending.action, delaySeconds = pending.delaySeconds, confirmed = true)
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = StatusError)
                ) { Text("Confirm") }
            },
            dismissButton = {
                TextButton(onClick = { confirmDialog = null }) { Text("Cancel") }
            }
        )
    }
}
