from talon import Module, ui

mod = Module()

# Keep the published executable path and working directory in sync.
# The arguments are passed separately: do not prefix the group name with a slash.
VOICE_LAUNCHER_EXE = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp\WinFormsApp.exe"
VOICE_LAUNCHER_DIRECTORY = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp"


@mod.action_class
class Actions:
    def run_application_voice_admin_windows_forms(self, searchTerm: str):
        """Runs VoiceAdmin WinForms app with the given search term"""
        ui.launch(
            path=VOICE_LAUNCHER_EXE,
            args=['/SearchIntelliSense', searchTerm],
            cwd=VOICE_LAUNCHER_DIRECTORY,
        )

    def run_application_voice_admin_windows_forms_launcher(self, category: str):
        """Launches VoiceAdmin WinForms app with a launcher category"""
        ui.launch(
            path=VOICE_LAUNCHER_EXE,
            args=['/Launcher', category],
            cwd=VOICE_LAUNCHER_DIRECTORY,
        )

    def run_application_voice_admin_windows_forms_multi_launch(self, name: str):
        """Launches every launcher linked to a Multiple Launcher group"""
        ui.launch(
            path=VOICE_LAUNCHER_EXE,
            args=['/MultiLaunch', name],
            cwd=VOICE_LAUNCHER_DIRECTORY,
        )
