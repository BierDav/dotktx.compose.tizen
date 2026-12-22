package tvscene.compose

import androidx.compose.ui.input.key.Key

internal const val KEY_INFO = 33
private const val DIGIT_0 = 19

/** Compose's name for a tvs_key; null for one that is not for the UI. Exit leaves the app, which the host does. */
internal fun composeKey(key: Int): Key? = when (key) {
    1 -> Key.DirectionUp
    2 -> Key.DirectionDown
    3 -> Key.DirectionLeft
    4 -> Key.DirectionRight
    5 -> Key.Enter
    6 -> Key.Back
    8 -> Key.Menu
    9 -> Key.MediaPlayPause
    10 -> Key.MediaPlay
    11 -> Key.MediaPause
    12 -> Key.MediaStop
    13 -> Key.MediaRewind
    14 -> Key.MediaFastForward
    15 -> Key.MediaPrevious
    16 -> Key.MediaNext
    17 -> Key.ChannelUp
    18 -> Key.ChannelDown
    DIGIT_0 -> Key.Zero
    DIGIT_0 + 1 -> Key.One
    DIGIT_0 + 2 -> Key.Two
    DIGIT_0 + 3 -> Key.Three
    DIGIT_0 + 4 -> Key.Four
    DIGIT_0 + 5 -> Key.Five
    DIGIT_0 + 6 -> Key.Six
    DIGIT_0 + 7 -> Key.Seven
    DIGIT_0 + 8 -> Key.Eight
    DIGIT_0 + 9 -> Key.Nine
    29 -> Key.ProgramRed
    30 -> Key.ProgramGreen
    31 -> Key.ProgramYellow
    32 -> Key.ProgramBlue
    KEY_INFO -> Key.Info
    else -> null
}
