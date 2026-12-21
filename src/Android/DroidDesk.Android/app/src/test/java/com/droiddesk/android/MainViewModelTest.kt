package com.droiddesk.android

import com.droiddesk.android.ui.DroidDeskScreen
import com.droiddesk.android.ui.MainViewModel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class MainViewModelTest {
    @Test
    fun initialState_isSplashAndDisconnected() {
        val viewModel = MainViewModel()
        val state = viewModel.uiState.value
        assertEquals(DroidDeskScreen.Splash, state.currentScreen)
        assertFalse(state.isConnected)
    }

    @Test
    fun onQrScanned_withInvalidPayload_setsErrorMessage() {
        val viewModel = MainViewModel()
        viewModel.onQrScanned("not-json")
        assertNotNull(viewModel.uiState.value.errorMessage)
    }

    @Test
    fun onQrScanned_withValidHttpsBootstrap_navigatesToConfirmation() {
        val viewModel = MainViewModel()
        val json = """
            {
              "targetDeviceId": "11111111-1111-1111-1111-111111111111",
              "targetDeviceName": "WORKSTATION-01",
              "challengeToken": "abcdef1234567890abcdef1234567890",
              "expiresAtUtc": "2026-12-20T13:00:00Z",
              "serverBaseUrl": "https://10.0.2.2:5001"
            }
        """.trimIndent()

        viewModel.onQrScanned(json)

        val state = viewModel.uiState.value
        assertNull(state.errorMessage)
        assertEquals(DroidDeskScreen.PairingConfirmation, state.currentScreen)
        assertEquals("WORKSTATION-01", state.pendingBootstrap?.targetDeviceName)
    }
}
