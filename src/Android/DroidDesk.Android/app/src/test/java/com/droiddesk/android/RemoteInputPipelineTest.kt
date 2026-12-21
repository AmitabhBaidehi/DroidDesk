package com.droiddesk.android

import com.droiddesk.android.ui.MainViewModel
import com.droiddesk.android.webrtc.RemoteInputCoordinateMapper
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class RemoteInputPipelineTest {

    @Test
    fun `coordinate mapper handles letterboxed portrait view and rejects black bars`() {
        val center = RemoteInputCoordinateMapper.mapToNormalized(500f, 1000f, 1000f, 2000f, 1280, 720)
        assertNotNull(center)
        assertEquals(0.5f, center!!.x, 0.01f)
        assertEquals(0.5f, center.y, 0.01f)

        assertNull(RemoteInputCoordinateMapper.mapToNormalized(500f, 100f, 1000f, 2000f, 1280, 720))
        assertNull(RemoteInputCoordinateMapper.mapToNormalized(500f, 1900f, 1000f, 2000f, 1280, 720))
        assertNull(RemoteInputCoordinateMapper.mapToNormalized(Float.NaN, 1000f, 1000f, 2000f, 1280, 720))
        assertNull(RemoteInputCoordinateMapper.mapToNormalized(500f, 1000f, 0f, 2000f, 1280, 720))
    }

    @Test
    fun `coordinate mapper handles pillarboxed landscape view`() {
        assertNull(RemoteInputCoordinateMapper.mapToNormalized(100f, 450f, 1600f, 900f, 800, 600))
        assertNull(RemoteInputCoordinateMapper.mapToNormalized(1500f, 450f, 1600f, 900f, 800, 600))
        val center = RemoteInputCoordinateMapper.mapToNormalized(800f, 450f, 1600f, 900f, 800, 600)
        assertNotNull(center)
        assertEquals(0.5f, center!!.x, 0.01f)
        assertEquals(0.5f, center.y, 0.01f)
    }

    @Test
    fun `parseResolution parses valid WxH and falls back safely`() {
        assertEquals(1920 to 1080, RemoteInputCoordinateMapper.parseResolution("1920x1080"))
        assertEquals(1280 to 720, RemoteInputCoordinateMapper.parseResolution("invalid"))
    }

    @Test
    fun `viewModel rejects invalid inputs and missing session or webrtc client`() {
        val vm = MainViewModel()
        assertFalse(vm.sendMouseTap(0.5f, 0.5f))
        assertFalse(vm.sendKeyInput(0x0D, true))

        vm.startRemoteSession("11111111-2222-3333-4444-555555555555")
        assertFalse(vm.sendMouseTap(-0.1f, 0.5f))
        assertFalse(vm.sendMouseTap(0.5f, 1.1f))
        assertFalse(vm.sendScroll(0.5f, 0.5f, 0))
        assertFalse(vm.sendScroll(0.5f, 0.5f, 1500))
        assertFalse(vm.sendKeyInput(0, true))
        assertFalse(vm.sendKeyInput(255, false))
        assertFalse(vm.sendKeyInput(256, false))
        vm.onDataChannelStateChanged(org.webrtc.DataChannel.State.CLOSED)
        vm.releaseAllActiveInputs(sendOverChannel = false)
    }
}
