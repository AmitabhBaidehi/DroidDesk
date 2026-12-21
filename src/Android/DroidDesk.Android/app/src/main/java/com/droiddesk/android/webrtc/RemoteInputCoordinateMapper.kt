package com.droiddesk.android.webrtc

import kotlin.math.max

/**
 * Maps touch coordinates in the Android viewer container to normalized [0f, 1f]
 * remote desktop coordinates, accounting for aspect-fit letterboxing.
 */
object RemoteInputCoordinateMapper {

    data class NormalizedPoint(val x: Float, val y: Float)

    fun mapToNormalized(
        touchX: Float,
        touchY: Float,
        viewWidth: Float,
        viewHeight: Float,
        videoWidth: Int,
        videoHeight: Int
    ): NormalizedPoint? {
        if (!touchX.isFinite() || !touchY.isFinite() ||
            !viewWidth.isFinite() || !viewHeight.isFinite() ||
            viewWidth <= 0f || viewHeight <= 0f ||
            videoWidth <= 0 || videoHeight <= 0
        ) {
            return null
        }

        val viewAspect = viewWidth / viewHeight
        val videoAspect = videoWidth.toFloat() / videoHeight.toFloat()

        val displayedWidth: Float
        val displayedHeight: Float
        val offsetX: Float
        val offsetY: Float

        if (viewAspect > videoAspect) {
            // Pillarbox (black bars on left and right)
            displayedHeight = viewHeight
            displayedWidth = displayedHeight * videoAspect
            offsetX = (viewWidth - displayedWidth) / 2f
            offsetY = 0f
        } else {
            // Letterbox (black bars on top and bottom)
            displayedWidth = viewWidth
            displayedHeight = displayedWidth / videoAspect
            offsetX = 0f
            offsetY = (viewHeight - displayedHeight) / 2f
        }

        if (displayedWidth <= 0f || displayedHeight <= 0f) return null

        val relX = touchX - offsetX
        val relY = touchY - offsetY

        if (relX < 0f || relX > displayedWidth || relY < 0f || relY > displayedHeight) {
            return null
        }

        val normX = (relX / displayedWidth).coerceIn(0f, 1f)
        val normY = (relY / displayedHeight).coerceIn(0f, 1f)
        return NormalizedPoint(normX, normY)
    }

    fun parseResolution(resolution: String): Pair<Int, Int> {
        val parts = resolution.trim().lowercase().split("x")
        if (parts.size == 2) {
            val w = parts[0].trim().toIntOrNull()
            val h = parts[1].trim().toIntOrNull()
            if (w != null && h != null && w > 0 && h > 0) {
                return w to h
            }
        }
        return 1280 to max(1, 720)
    }
}
