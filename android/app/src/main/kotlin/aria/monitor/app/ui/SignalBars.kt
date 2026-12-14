package aria.monitor.app.ui

import aria.monitor.R
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.dp

private val SignalBarHeights = listOf(6.dp, 9.dp, 12.dp, 15.dp)
private val SignalBarShape = RoundedCornerShape(1.dp)

internal fun qualityLabelRes(level: Int): Int =
    when (level.coerceIn(0, 4)) {
        0 -> R.string.quality_none
        1 -> R.string.quality_weak
        2 -> R.string.quality_medium
        3 -> R.string.quality_good
        else -> R.string.quality_excellent
    }

@Composable
internal fun SignalBars(level: Int, modifier: Modifier = Modifier) {
    val bars = level.coerceIn(0, 4)
    val labelRes = qualityLabelRes(bars)
    val filled = when (bars) {
        0 -> StageColors.Fault
        1, 2 -> StageColors.Signal
        else -> StageColors.Ok
    }
    val description = stringResource(R.string.quality_description, stringResource(labelRes))
    Row(
        modifier = modifier.clearAndSetSemantics { contentDescription = description },
        verticalAlignment = Alignment.Bottom,
        horizontalArrangement = Arrangement.spacedBy(3.dp),
    ) {
        repeat(SignalBarHeights.size) { index ->
            Box(
                Modifier
                    .width(4.dp)
                    .height(SignalBarHeights[index])
                    .background(if (index < bars) filled else StageColors.SurfaceHigh, SignalBarShape),
            )
        }
        Text(
            text = stringResource(labelRes),
            style = StageText.Chip,
            color = filled,
            maxLines = 1,
            modifier = Modifier.padding(start = 2.dp),
        )
    }
}
