from talon import Module, ui

mod = Module()

@mod.action_class
class Actions:
    def run_application_voice_admin_windows_forms(self, searchTerm: str):
        """Runs VoiceAdmin WinForms app with the given search term"""
        commandline = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp\WinFormsApp.exe"
        args = [' /SearchIntelliSense', f'/{searchTerm}']
        cwd = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp"
        ui.launch(path=commandline, args=args, cwd=cwd)

    def run_application_voice_admin_windows_forms_launcher(self, category: str):
        """Launches VoiceAdmin WinForms app with a launcher category"""
        commandline = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp\WinFormsApp.exe"
        args = [' /Launcher', f'/{category}']
        cwd = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp"
        ui.launch(path=commandline, args=args, cwd=cwd)

    def run_application_voice_admin_windows_forms_multi_launch(self, name: str):
        """Launches every launcher linked to a Multiple Launcher group"""
        commandline = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp\WinFormsApp.exe"
        cwd = r"C:\Users\<you>\Downloads\VoiceLauncherBlazor-win-x64\WinFormsApp"
        # Pass the switch and group description as separate arguments.
        # The group description does not need a leading slash.
        ui.launch(path=commandline, args=['/MultiLaunch', name], cwd=cwd)
