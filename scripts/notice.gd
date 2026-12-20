extends SceneTree

func _initialize():
    var out = FileAccess.open(OS.get_cmdline_user_args()[0], FileAccess.WRITE)
    if not out:
        quit(1)
        return
    out.store_line(Engine.get_license_text())
    out.store_line(JSON.stringify(Engine.get_copyright_info(), "  "))
    var licenses = Engine.get_license_info()
    for key in licenses:
        out.store_line("\n" + key + "\n" + licenses[key])
    out.close()
    quit()
