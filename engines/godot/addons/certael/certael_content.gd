extends RefCounted
## Desktop add-on content. Pass the server-approved profile and SHA-256.
## Call before loading game scenes. A different policy requires a fresh process.
static var _mounted_policy := ""
static var _partial := false


static func mount_approved(root: String, profile: String, digest: String) -> Error:
	if _partial:
		return ERR_ALREADY_IN_USE
	if profile not in ["casual", "ranked", "tournament"] or digest.length() != 64:
		return ERR_INVALID_PARAMETER
	var folder := DirAccess.open(root)
	if folder == null or folder.is_link("content") or folder.is_link("certael-content.json"):
		return ERR_FILE_BAD_PATH
	var source := FileAccess.open(root.path_join("certael-content.json"), FileAccess.READ)
	if source == null or source.get_length() > 32768:
		return ERR_FILE_CANT_READ
	var bytes := source.get_buffer(source.get_length())
	var hash := HashingContext.new()
	hash.start(HashingContext.HASH_SHA256)
	hash.update(bytes)
	if hash.finish().hex_encode() != digest:
		return ERR_FILE_CORRUPT
	var data: Variant = JSON.parse_string(bytes.get_string_from_utf8())
	if not data is Dictionary or data.get("schema") != 1 or data.get("profile") != profile:
		return ERR_INVALID_DATA
	var packs: Variant = data.get("packs")
	if not packs is Dictionary or packs.size() > 128:
		return ERR_INVALID_DATA
	if not _mounted_policy.is_empty():
		return OK if _mounted_policy == digest else ERR_ALREADY_IN_USE
	var path := root.path_join("content")
	var dir := DirAccess.open(path)
	if dir == null:
		return ERR_FILE_BAD_PATH
	dir.include_hidden = true
	if dir.get_directories().size() != 0 or dir.get_files().size() != packs.size():
		return ERR_INVALID_DATA
	var names := dir.get_files()
	var valid := RegEx.create_from_string("^[A-Za-z0-9][A-Za-z0-9_-]{0,95}[.]pck$")
	var seen := {}
	for name in names:
		if dir.is_link(name) or valid.search(name) == null or seen.has(name.to_lower()):
			return ERR_INVALID_DATA
		seen[name.to_lower()] = true
		if profile != "casual" and name.to_lower().begins_with("mod-"):
			return ERR_UNAUTHORIZED
		var actual := FileAccess.get_sha256(path.path_join(name))
		if actual.length() != 64 or packs.get(name) != actual:
			return ERR_FILE_CORRUPT
	# Verify the whole inventory before the first mount. Never overwrite existing paths.
	_partial = true
	names.sort()
	for name in names:
		if not ProjectSettings.load_resource_pack(path.path_join(name), false):
			return ERR_FILE_CANT_OPEN
	_mounted_policy = digest
	_partial = false
	return OK
