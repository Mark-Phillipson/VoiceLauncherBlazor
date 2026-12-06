"""Connects cursorless-talon to the Cursorless Visual Studio extension.

Requires the community repository (command client) and cursorless-talon. Spoken forms, the
alphabet, and hat colour/shape names all come from your existing Cursorless setup.
"""

from talon import Context, Module, actions

mod = Module()
ctx = Context()

# Matched on the executable so that every Visual Studio version is covered.
mod.apps.visual_studio_cursorless = r"""
os: windows
and app.exe: devenv.exe
"""

ctx.matches = r"""
app: visual_studio_cursorless
"""

ctx.tags = ["user.cursorless", "user.command_client"]


@ctx.action_class("code")
class CodeActions:
    def language():
        # The community snippet list is filtered by code.language. Visual Studio does
        # not expose that Talon context automatically, so derive it from the active file.
        extension = actions.win.file_ext().lower()
        return {
            ".cs": "csharp",
            ".cshtml": "html",
            ".razor": "html",
            ".html": "html",
            ".xml": "xml",
            ".js": "javascript",
            ".jsx": "javascriptreact",
            ".ts": "typescript",
            ".tsx": "typescriptreact",
            ".css": "css",
            ".scss": "scss",
            ".sql": "sql",
            ".json": "json",
            ".py": "python",
            ".md": "markdown",
        }.get(extension, "")


@ctx.action_class("user")
class UserActions:
    def command_server_directory() -> str:
        # Must match the directory created by the Visual Studio extension.
        return "visual-studio-command-server"

    def move_cursor_to_next_snippet_stop():
        # Let Visual Studio's active native snippet session move to the next placeholder.
        actions.key("tab")
