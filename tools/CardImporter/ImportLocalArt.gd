extends SceneTree

# Godot --headless --script tools/CardImporter/ImportLocalArt.gd -- <setN.json> <原图目录> <卡图输出目录>
# 只转换格式，完整保留源图尺寸与构图；artSource 的文件名对应素材编号。
func _init() -> void:
    var args := OS.get_cmdline_user_args()
    if args.size() != 3:
        printerr("用法：ImportLocalArt.gd <setN.json> <原图目录> <卡图输出目录>")
        quit(1)
        return
    var cards = JSON.parse_string(FileAccess.get_file_as_string(args[0]))
    if not cards is Array:
        printerr("无法读取卡牌数组：", args[0])
        quit(1)
        return
    if DirAccess.make_dir_recursive_absolute(args[2]) != OK:
        printerr("无法创建输出目录：", args[2])
        quit(1)
        return
    for card in cards:
        var raw_src := str(card.get("artSource", ""))
        var output_path: String = args[2].path_join(str(card["id"]) + ".webp")
        if raw_src.begins_with("http://") or raw_src.begins_with("https://"):
            if FileAccess.file_exists(output_path):
                print(card["id"], " (url cached)")
                continue
        var source_path: String = args[1].path_join(raw_src.get_file())
        var img := Image.load_from_file(source_path)
        if img == null:
            printerr("无法读取原图：", source_path)
            quit(1)
            return
        if img.get_width() != img.get_height():
            printerr("卡图必须是正方形：", source_path)
            quit(1)
            return
        var error := img.save_webp(output_path, false)
        if error != OK:
            printerr("卡图转换失败：", output_path, "，错误：", error)
            quit(1)
            return
        print(card["id"], " ", img.get_width(), "x", img.get_height())
    quit()
