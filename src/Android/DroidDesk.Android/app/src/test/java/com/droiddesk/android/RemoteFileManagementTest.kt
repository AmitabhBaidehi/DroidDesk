package com.droiddesk.android

import com.droiddesk.android.network.FileTransferProgress
import com.droiddesk.android.network.RemoteFilePathUtils
import com.droiddesk.android.ui.MainViewModel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RemoteFileManagementTest {

    @Test
    fun `path utilities handle parent child and breadcrumbs cleanly`() {
        assertEquals("", RemoteFilePathUtils.parentRelativePath(""))
        assertEquals("", RemoteFilePathUtils.parentRelativePath("docs"))
        assertEquals("docs", RemoteFilePathUtils.parentRelativePath("docs/reports"))
        assertEquals("docs/reports/q1", RemoteFilePathUtils.childRelativePath("docs/reports", "q1"))

        val crumbs = RemoteFilePathUtils.buildBreadcrumbs("shared_files", "docs/2026")
        assertEquals(
            listOf("shared_files" to "", "docs" to "docs", "2026" to "docs/2026"),
            crumbs
        )
    }

    @Test
    fun `file name validation and size formatting behave safely`() {
        assertTrue(RemoteFilePathUtils.isValidEntryName("report.pdf"))
        assertFalse(RemoteFilePathUtils.isValidEntryName(""))
        assertFalse(RemoteFilePathUtils.isValidEntryName(".."))
        assertFalse(RemoteFilePathUtils.isValidEntryName("a/b"))
        assertFalse(RemoteFilePathUtils.isValidEntryName("a:stream"))
        assertFalse(RemoteFilePathUtils.isValidEntryName("bad."))

        assertEquals("512 B", RemoteFilePathUtils.formatFileSize(512))
        assertEquals("1.0 KB", RemoteFilePathUtils.formatFileSize(1024))
        assertEquals("1.0 MB", RemoteFilePathUtils.formatFileSize(1024L * 1024L))
    }

    @Test
    fun `transfer progress clamps fraction safely`() {
        assertEquals(0f, FileTransferProgress("a.bin", true, 0L, 0L).fraction, 0.001f)
        assertEquals(0.5f, FileTransferProgress("a.bin", true, 50L, 100L).fraction, 0.001f)
        assertEquals(1f, FileTransferProgress("a.bin", false, 120L, 100L).fraction, 0.001f)
    }

    @Test
    fun `viewModel rejects invalid folder name and handles cancel cleanly`() {
        val vm = MainViewModel()
        vm.createFolder("../escape")
        assertEquals("Please enter a valid folder name.", vm.uiState.value.fileManager.errorMessage)

        vm.clearFileMessages()
        assertNull(vm.uiState.value.fileManager.errorMessage)

        vm.cancelActiveTransfer()
        assertNull(vm.uiState.value.fileManager.activeTransfer)
        assertEquals("Transfer cancelled.", vm.uiState.value.fileManager.statusMessage)
    }
}
