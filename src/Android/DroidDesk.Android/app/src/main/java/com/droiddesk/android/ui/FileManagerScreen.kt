package com.droiddesk.android.ui

import android.net.Uri
import android.provider.OpenableColumns
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.InsertDriveFile
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.droiddesk.android.network.RemoteFileEntry
import com.droiddesk.android.network.RemoteFilePathUtils
import com.droiddesk.android.ui.components.AuroraEmptyState
import com.droiddesk.android.ui.theme.AuroraCyan
import com.droiddesk.android.ui.theme.AuroraViolet
import com.droiddesk.android.ui.theme.CobaltBlue
import com.droiddesk.android.ui.theme.PureWhite
import com.droiddesk.android.ui.theme.StatusError
import com.droiddesk.android.ui.theme.StatusOnline

@Composable
fun FileManagerScreen(state: MainUiState, viewModel: MainViewModel) {
    val context = LocalContext.current
    val fm = state.fileManager
    val device = state.pairedDevice

    var showCreateFolderDialog by remember { mutableStateOf(false) }
    var newFolderName by remember { mutableStateOf("") }
    var entryToRename by remember { mutableStateOf<RemoteFileEntry?>(null) }
    var renameValue by remember { mutableStateOf("") }
    var entryToDelete by remember { mutableStateOf<RemoteFileEntry?>(null) }
    var pendingDownloadEntry by remember { mutableStateOf<RemoteFileEntry?>(null) }

    LaunchedEffect(device?.deviceId) {
        if (device != null && fm.roots.isEmpty() && !fm.isLoading) {
            viewModel.loadFileRoots()
        }
    }

    val uploadLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument()
    ) { uri: Uri? ->
        if (uri != null) {
            var displayName = "uploaded_file"
            var fileSize = -1L
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val nameIdx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    val sizeIdx = cursor.getColumnIndex(OpenableColumns.SIZE)
                    if (nameIdx >= 0 && !cursor.isNull(nameIdx)) displayName = cursor.getString(nameIdx)
                    if (sizeIdx >= 0 && !cursor.isNull(sizeIdx)) fileSize = cursor.getLong(sizeIdx)
                }
            }
            viewModel.uploadFile(
                fileName = displayName,
                contentLength = fileSize,
                openStream = {
                    context.contentResolver.openInputStream(uri)
                        ?: error("Unable to open the selected file.")
                }
            )
        }
    }

    val downloadLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.CreateDocument("*/*")
    ) { uri: Uri? ->
        val entry = pendingDownloadEntry
        pendingDownloadEntry = null
        if (uri != null && entry != null) {
            val out = context.contentResolver.openOutputStream(uri)
            if (out != null) {
                viewModel.downloadFile(entry, out)
            }
        }
    }

    Column(
        modifier = Modifier.fillMaxSize(),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        // Connected workstation header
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
                    Icon(Icons.Default.Computer, contentDescription = null, tint = CobaltBlue)
                    Column {
                        Text(
                            text = device?.deviceName ?: "No Workstation Paired",
                            style = MaterialTheme.typography.titleSmall,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            text = if (device?.isOnline == true) "Online • Secure File Access" else "Offline",
                            style = MaterialTheme.typography.bodySmall,
                            color = if (device?.isOnline == true) StatusOnline else MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                }
                IconButton(onClick = { viewModel.refreshCurrentDirectory() }, enabled = !fm.isLoading) {
                    Icon(Icons.Default.Refresh, contentDescription = "Refresh")
                }
            }
        }

        // Permitted root chips
        if (fm.roots.isNotEmpty()) {
            Row(
                modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                fm.roots.forEach { rootAlias ->
                    FilterChip(
                        selected = rootAlias == fm.activeRootAlias,
                        onClick = { viewModel.openFileDirectory(rootAlias, "") },
                        label = { Text(rootAlias) }
                    )
                }
            }
        }

        // Action toolbar
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            Button(
                onClick = { uploadLauncher.launch(arrayOf("*/*")) },
                enabled = fm.activeRootAlias.isNotBlank() && fm.activeTransfer == null,
                colors = ButtonDefaults.buttonColors(containerColor = CobaltBlue),
                modifier = Modifier.weight(1f)
            ) {
                Icon(Icons.Default.Upload, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text("Upload")
            }
            OutlinedButton(
                onClick = {
                    newFolderName = ""
                    showCreateFolderDialog = true
                },
                enabled = fm.activeRootAlias.isNotBlank(),
                modifier = Modifier.weight(1f)
            ) {
                Icon(Icons.Default.CreateNewFolder, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text("New Folder")
            }
        }

        // Breadcrumbs + parent button
        if (fm.activeRootAlias.isNotBlank()) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                if (fm.currentRelativePath.isNotBlank()) {
                    IconButton(
                        onClick = { viewModel.navigateUpDirectory() },
                        modifier = Modifier.size(32.dp)
                    ) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Parent folder", modifier = Modifier.size(18.dp))
                    }
                }
                Row(
                    modifier = Modifier.weight(1f).horizontalScroll(rememberScrollState()),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    val crumbs = RemoteFilePathUtils.buildBreadcrumbs(fm.activeRootAlias, fm.currentRelativePath)
                    crumbs.forEachIndexed { idx, (label, path) ->
                        Text(
                            text = label,
                            style = MaterialTheme.typography.labelMedium,
                            color = if (idx == crumbs.lastIndex) CobaltBlue else MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier
                                .clickable { viewModel.openFileDirectory(fm.activeRootAlias, path) }
                                .padding(horizontal = 4.dp, vertical = 2.dp)
                        )
                        if (idx < crumbs.lastIndex) {
                            Text("/", color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        }

        // Active transfer progress bar
        fm.activeTransfer?.let { transfer ->
            Surface(
                shape = RoundedCornerShape(12.dp),
                color = MaterialTheme.colorScheme.surfaceVariant,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = "${if (transfer.isUpload) "Uploading" else "Downloading"} ${transfer.fileName}",
                            style = MaterialTheme.typography.labelMedium,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f)
                        )
                        TextButton(onClick = { viewModel.cancelActiveTransfer() }) {
                            Text("Cancel", color = StatusError)
                        }
                    }
                    if (transfer.totalBytes > 0L) {
                        LinearProgressIndicator(
                            progress = { transfer.fraction },
                            modifier = Modifier.fillMaxWidth(),
                            color = CobaltBlue
                        )
                        Text(
                            text = "${RemoteFilePathUtils.formatFileSize(transfer.bytesTransferred)} / ${RemoteFilePathUtils.formatFileSize(transfer.totalBytes)} (${(transfer.fraction * 100).toInt()}%)",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    } else {
                        LinearProgressIndicator(modifier = Modifier.fillMaxWidth(), color = CobaltBlue)
                        Text(
                            text = RemoteFilePathUtils.formatFileSize(transfer.bytesTransferred),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                }
            }
        }

        // Status / Error banners
        fm.errorMessage?.let { err ->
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
                    TextButton(onClick = { viewModel.clearFileMessages() }) { Text("Dismiss") }
                }
            }
        }

        fm.statusMessage?.let { msg ->
            Surface(
                shape = RoundedCornerShape(12.dp),
                color = StatusOnline.copy(alpha = 0.14f),
                modifier = Modifier.fillMaxWidth()
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Text(msg, style = MaterialTheme.typography.bodySmall, color = StatusOnline, modifier = Modifier.weight(1f))
                    TextButton(onClick = { viewModel.clearFileMessages() }) { Text("OK") }
                }
            }
        }

        // Content area
        when {
            fm.isLoading && fm.entries.isEmpty() -> {
                Box(modifier = Modifier.fillMaxWidth().padding(32.dp), contentAlignment = Alignment.Center) {
                    CircularProgressIndicator(color = CobaltBlue)
                }
            }
            fm.entries.isEmpty() && fm.errorMessage == null -> {
                AuroraEmptyState(
                    title = "Empty Folder",
                    description = "Upload a file or create a new folder to get started.",
                    actionLabel = "Refresh",
                    onAction = { viewModel.refreshCurrentDirectory() }
                )
            }
            else -> {
                Column(
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    fm.entries.forEach { entry ->
                        FileEntryRow(
                            entry = entry,
                            onOpen = {
                                if (entry.isDirectory) {
                                    viewModel.openFileDirectory(fm.activeRootAlias, entry.relativePath)
                                } else {
                                    pendingDownloadEntry = entry
                                    downloadLauncher.launch(entry.name)
                                }
                            },
                            onDownload = {
                                pendingDownloadEntry = entry
                                downloadLauncher.launch(entry.name)
                            },
                            onRename = {
                                entryToRename = entry
                                renameValue = entry.name
                            },
                            onDelete = { entryToDelete = entry }
                        )
                    }
                }
            }
        }
    }

    if (showCreateFolderDialog) {
        AlertDialog(
            onDismissRequest = { showCreateFolderDialog = false },
            title = { Text("Create Folder") },
            text = {
                OutlinedTextField(
                    value = newFolderName,
                    onValueChange = { newFolderName = it },
                    label = { Text("Folder name") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
            },
            confirmButton = {
                Button(onClick = {
                    showCreateFolderDialog = false
                    viewModel.createFolder(newFolderName)
                }) { Text("Create") }
            },
            dismissButton = {
                TextButton(onClick = { showCreateFolderDialog = false }) { Text("Cancel") }
            }
        )
    }

    entryToRename?.let { target ->
        AlertDialog(
            onDismissRequest = { entryToRename = null },
            title = { Text("Rename ${if (target.isDirectory) "Folder" else "File"}") },
            text = {
                OutlinedTextField(
                    value = renameValue,
                    onValueChange = { renameValue = it },
                    label = { Text("New name") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
            },
            confirmButton = {
                Button(onClick = {
                    entryToRename = null
                    viewModel.renameEntry(target, renameValue)
                }) { Text("Rename") }
            },
            dismissButton = {
                TextButton(onClick = { entryToRename = null }) { Text("Cancel") }
            }
        )
    }

    entryToDelete?.let { target ->
        AlertDialog(
            onDismissRequest = { entryToDelete = null },
            title = { Text("Delete ${if (target.isDirectory) "Folder" else "File"}?") },
            text = {
                Text("Are you sure you want to permanently delete \"${target.name}\"?${if (target.isDirectory) " All items inside it will also be deleted." else ""}")
            },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = StatusError),
                    onClick = {
                        entryToDelete = null
                        viewModel.deleteEntry(target)
                    }
                ) { Text("Delete", color = PureWhite) }
            },
            dismissButton = {
                TextButton(onClick = { entryToDelete = null }) { Text("Cancel") }
            }
        )
    }
}

@Composable
private fun FileEntryRow(
    entry: RemoteFileEntry,
    onOpen: () -> Unit,
    onDownload: () -> Unit,
    onRename: () -> Unit,
    onDelete: () -> Unit
) {
    var menuExpanded by remember { mutableStateOf(false) }
    val modifiedShort = entry.lastModifiedUtc.take(10)

    Surface(
        shape = RoundedCornerShape(12.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth().clickable { onOpen() }
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            Box(
                modifier = Modifier
                    .size(40.dp)
                    .background(
                        if (entry.isDirectory) AuroraViolet.copy(alpha = 0.14f) else AuroraCyan.copy(alpha = 0.14f),
                        RoundedCornerShape(10.dp)
                    ),
                contentAlignment = Alignment.Center
            ) {
                Icon(
                    imageVector = if (entry.isDirectory) Icons.Default.Folder else Icons.AutoMirrored.Filled.InsertDriveFile,
                    contentDescription = null,
                    tint = if (entry.isDirectory) AuroraViolet else AuroraCyan
                )
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = entry.name,
                    style = MaterialTheme.typography.titleSmall,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                Text(
                    text = if (entry.isDirectory) {
                        if (modifiedShort.isNotBlank()) "Folder • $modifiedShort" else "Folder"
                    } else {
                        val size = RemoteFilePathUtils.formatFileSize(entry.sizeBytes)
                        if (modifiedShort.isNotBlank()) "$size • $modifiedShort" else size
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
            Box {
                IconButton(onClick = { menuExpanded = true }) {
                    Icon(Icons.Default.MoreVert, contentDescription = "More actions")
                }
                DropdownMenu(expanded = menuExpanded, onDismissRequest = { menuExpanded = false }) {
                    if (!entry.isDirectory) {
                        DropdownMenuItem(
                            text = { Text("Download") },
                            leadingIcon = { Icon(Icons.Default.Download, contentDescription = null) },
                            onClick = {
                                menuExpanded = false
                                onDownload()
                            }
                        )
                    }
                    DropdownMenuItem(
                        text = { Text("Rename") },
                        leadingIcon = { Icon(Icons.Default.Edit, contentDescription = null) },
                        onClick = {
                            menuExpanded = false
                            onRename()
                        }
                    )
                    DropdownMenuItem(
                        text = { Text("Delete", color = StatusError) },
                        leadingIcon = { Icon(Icons.Default.Delete, contentDescription = null, tint = StatusError) },
                        onClick = {
                            menuExpanded = false
                            onDelete()
                        }
                    )
                }
            }
        }
    }
}
