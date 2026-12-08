# Example Talon commands for the Multiple Launcher feature (issue #102).
# Install the Python action from docs/open_application_example.py and update its executable path.
#
# General command: say "multi launch" followed by a saved group name.
multi launch <user.text>:
    user.run_application_voice_admin_windows_forms_multi_launch(user.text)

# Fixed phrases can be copied directly from the Multiple Launchers page.
# Example for a group named "Twitch Setup":
start twitch setup:
    user.run_application_voice_admin_windows_forms_multi_launch("Twitch Setup")
