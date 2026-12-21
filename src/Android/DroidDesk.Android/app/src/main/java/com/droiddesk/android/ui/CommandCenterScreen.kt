package com.droiddesk.android.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.droiddesk.android.network.CommandProfileUiModel
import com.droiddesk.android.ui.theme.AuroraViolet
import com.droiddesk.android.ui.theme.CobaltBlue
import com.droiddesk.android.ui.theme.DarkNavy950
import com.droiddesk.android.ui.theme.PureWhite
import com.droiddesk.android.ui.theme.StatusError
import com.droiddesk.android.ui.theme.StatusOnline

@Composable
fun CommandCenterScreen(state: MainUiState, viewModel: MainViewModel) {
    val cc = state.commandCenter
    val device = state.pairedDevice
    var pendingConfirm by remember { mutableStateOf<CommandProfileUiModel?>(null) }

    LaunchedEffect(device?.deviceId) {
        if (device != null && cc.profiles.isEmpty() && !cc.isLoadingProfiles) {
            viewModel.loadCommandProfiles()
        }
    }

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
                    Icon(Icons.Default.Terminal, contentDescription = null, tint = AuroraViolet)
                    Column {
                        Text(device?.deviceName ?: "No Workstation", style = MaterialTheme.typography.titleSmall)
                        Text("Allowlisted Agent Commands", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
                IconButton(onClick = { viewModel.loadCommandProfiles() }, enabled = !cc.isLoadingProfiles) {
                    Icon(Icons.Default.Refresh, contentDescription = "Refresh profiles")
                }
            }
        }

        // Running progress + Cancel button
        cc.runningCommandKey?.let { key ->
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
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            if (cc.isCancelling) "Cancelling $key..." else "Running $key...",
                            style = MaterialTheme.typography.labelMedium
                        )
                        cc.runningCommandId?.takeIf { it.isNotBlank() }?.let { id ->
                            Text(
                                "id ${id.take(8)}",
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                    }
                    TextButton(
                        onClick = { viewModel.cancelActiveCommand() },
                        enabled = !cc.isCancelling
                    ) {
                        Text("Cancel", color = StatusError)
                    }
                }
            }
        }

        // Error banner
        cc.errorMessage?.let { err ->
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
                    TextButton(onClick = { viewModel.clearCommandMessages() }) { Text("Dismiss") }
                }
            }
        }

        // Output card
        cc.lastResult?.let { res ->
            val ok = res.state == "Succeeded"
            Surface(
                shape = RoundedCornerShape(14.dp),
                border = BorderStroke(1.dp, if (ok) StatusOnline else StatusError),
                color = DarkNavy950,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = "${res.commandKey} • ${res.state}",
                            style = MaterialTheme.typography.labelLarge,
                            color = if (ok) StatusOnline else StatusError
                        )
                        if (res.exitCode != null) {
                            Text("exit ${res.exitCode}", style = MaterialTheme.typography.labelSmall, color = PureWhite.copy(alpha = 0.7f))
                        }
                    }
                    if (!res.standardOutput.isNullOrBlank()) {
                        Box(modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState())) {
                            Text(
                                text = res.standardOutput,
                                style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                                color = PureWhite
                            )
                        }
                    }
                    if (!res.standardError.isNullOrBlank()) {
                        Text(
                            text = res.standardError,
                            style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                            color = StatusError
                        )
                    }
                    if (res.completedAtUtc.isNotBlank()) {
                        Text(
                            text = "Completed: ${res.completedAtUtc.take(19).replace('T', ' ')} UTC",
                            style = MaterialTheme.typography.labelSmall,
                            color = PureWhite.copy(alpha = 0.55f)
                        )
                    }
                }
            }
        }

        // Command profiles list
        if (cc.isLoadingProfiles && cc.profiles.isEmpty()) {
            Box(modifier = Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = CobaltBlue)
            }
        } else {
            cc.profiles.forEach { profile ->
                Surface(
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
                    color = MaterialTheme.colorScheme.surface,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(profile.title, style = MaterialTheme.typography.titleSmall)
                            Text(profile.description, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        Button(
                            onClick = {
                                if (profile.requiresConfirmation) {
                                    pendingConfirm = profile
                                } else {
                                    viewModel.runRemoteCommand(profile.key)
                                }
                            },
                            enabled = cc.runningCommandKey == null,
                            colors = ButtonDefaults.buttonColors(containerColor = CobaltBlue)
                        ) {
                            Text("Run")
                        }
                    }
                }
            }
        }
    }

    pendingConfirm?.let { profile ->
        AlertDialog(
            onDismissRequest = { pendingConfirm = null },
            title = { Text("Run ${profile.title}?") },
            text = { Text("${profile.description}\n\nThis command runs strictly read-only on ${device?.deviceName ?: "the paired PC"}.") },
            confirmButton = {
                Button(onClick = {
                    pendingConfirm = null
                    viewModel.runRemoteCommand(profile.key)
                }) { Text("Run") }
            },
            dismissButton = {
                TextButton(onClick = { pendingConfirm = null }) { Text("Cancel") }
            }
        )
    }
}
