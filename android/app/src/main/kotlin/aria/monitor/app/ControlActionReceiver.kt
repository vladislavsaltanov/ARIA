package aria.monitor.app

import aria.monitor.core.RemoteCommand
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

internal fun controlToggleCommand(status: String?): RemoteCommand =
    if (status == "Playing") RemoteCommand.Pause else RemoteCommand.Play

internal fun controlCommandForAction(action: String?, status: String?): RemoteCommand? =
    when (action) {
        CONTROL_ACTION_TOGGLE -> controlToggleCommand(status)
        CONTROL_ACTION_NEXT -> RemoteCommand.Next
        else -> null
    }

class ControlActionReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val session = AppStores.control(context)
        val command = controlCommandForAction(intent.action, session.state.value.transport?.status) ?: return
        session.send(command)
    }
}
