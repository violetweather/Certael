extends SceneTree

const Content := preload("res://addons/certael/certael_content.gd")


func _initialize() -> void:
	var base := OS.get_user_data_dir().path_join("trial-" + str(OS.get_process_id()) + "-" + str(Time.get_ticks_usec()))
	if not trial(base):
		printerr("Content test failed")
		quit(1)
		return
	print("CERTAEL_CONTENT_OK")
	quit()


func trial(base: String) -> bool:
	var folder := base.path_join("content")
	if DirAccess.make_dir_recursive_absolute(folder) != OK:
		return false
	var src := base.path_join("trial.txt")
	var text := FileAccess.open(src, FileAccess.WRITE)
	text.store_string("verified pack")
	text.close()
	var pack := folder.path_join("arena.pck")
	var builder := PCKPacker.new()
	if builder.pck_start(pack) != OK or builder.add_file("res://trial-data.txt", src) != OK or builder.flush() != OK:
		return false
	var path := base.path_join("certael-content.json")
	var index := FileAccess.open(path, FileAccess.WRITE)
	index.store_string(JSON.stringify({"schema": 1, "profile": "ranked", "packs": {"arena.pck": FileAccess.get_sha256(pack)}}))
	index.close()
	var digest := FileAccess.get_sha256(path)
	if Content.mount_approved(base, "ranked", "0".repeat(64)) != ERR_FILE_CORRUPT:
		return false
	if Content.mount_approved(base, "casual", digest) != ERR_INVALID_DATA:
		return false
	var extra := folder.path_join("extra.pck")
	DirAccess.copy_absolute(pack, extra)
	if Content.mount_approved(base, "ranked", digest) != ERR_INVALID_DATA:
		return false
	DirAccess.remove_absolute(extra)
	var hidden := folder.path_join(".extra.pck")
	DirAccess.copy_absolute(pack, hidden)
	if Content.mount_approved(base, "ranked", digest) != ERR_INVALID_DATA:
		return false
	DirAccess.remove_absolute(hidden)
	if FileAccess.file_exists("res://trial-data.txt") or Content.mount_approved(base, "ranked", digest) != OK:
		return false
	var passed := FileAccess.get_file_as_string("res://trial-data.txt") == "verified pack"
	for item in [src, pack, path, folder, base]:
		DirAccess.remove_absolute(item)
	return passed
