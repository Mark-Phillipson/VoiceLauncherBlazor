# Example Talon commands for the Multiple Launcher feature (issue #102).
# Needs the Python action from docs/open_application_example.py
# (user.run_application_voice_admin_windows_forms_multi_launch) in your Talon user folder,
# with the WinFormsApp.exe path edited to match your machine.
#
# The text you pass is matched against the Description of a Multiple Launcher
# (case-insensitive; if there is no exact match the shortest description containing it wins).

# Say "multi launch <anything>" - e.g. "multi launch morning setup" starts every launcher
# linked to the Multiple Launcher called "Morning Setup".
multi launch <user.text>:
    user.run_application_voice_admin_windows_forms_multi_launch(user.text)

# Fixed phrases for groups you use a lot. The string must match (part of) the group's description.
start my morning:
    user.run_application_voice_admin_windows_forms_multi_launch("Morning Setup")

start coding session:
    user.run_application_voice_admin_windows_forms_multi_launch("Coding")

start meeting:
    user.run_application_voice_admin_windows_forms_multi_launch("Meeting")
