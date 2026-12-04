app: visual_studio_cursorless
-

# Cursorless commands such as "take blue air" and "chuck air" come from cursorless-talon itself.

toggle hats:
    key(alt-t)
    sleep(20ms)
    key(h)
    sleep(20ms)
    key(enter)

# Razor and CSHTML default to HTML scopes. Switch the active document explicitly when needed.
language html:
    key(ctrl-shift-f18)

language c sharp:
    key(ctrl-shift-f19)

# Easier-to-recognise alias when Talon confuses "sharp" with similar-sounding words.
language code:
    key(ctrl-shift-f19)
