# Talon voice commands for VoiceLauncherBlazor.
# Install the matching Python action from docs/open_application_example.py first.
#
# General command: say "multi launch" followed by a saved group name.
multi launch <user.text>:
    user.run_application_voice_admin_windows_forms_multi_launch(user.text)

# You can also copy a fixed command for an individual group from the
# Multiple Launchers page. For example:
#
# start twitch setup:
#     user.run_application_voice_admin_windows_forms_multi_launch("Twitch Setup")
