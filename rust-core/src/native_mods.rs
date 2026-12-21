use crate::hook_engine::{compile_mod_cpp, CompileResult};
use crate::plugins_mtp::is_safe_identifier;
use serde::{Deserialize, Serialize};
use std::fs;
use std::path::{Component, Path, PathBuf};

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct WindhawkModHeader {
    pub name: String,
    pub description: String,
    pub version: String,
    pub author: String,
    pub includes: Vec<String>,
    pub excludes: Vec<String>,
    pub readme: String,
    pub settings_yaml: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct YamlOptionItem {
    pub value: String,
    pub label: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct YamlSettingField {
    pub key: String,
    pub display_name: String,
    pub description: String,
    pub field_type: String,
    pub default_value: String,
    pub options: Vec<YamlOptionItem>,
}

pub fn mods_cache_dir() -> PathBuf {
    let local = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("."));
    local.join("MyTweakerStudio").join("compiled_mods")
}

fn managed_dll_roots() -> Vec<PathBuf> {
    let mut roots = vec![mods_cache_dir()];
    if let Some(local) = std::env::var_os("LOCALAPPDATA") {
        roots.push(PathBuf::from(local).join("MyTweakerStudio").join("mods"));
    }
    if let Some(common) = std::env::var_os("PROGRAMDATA") {
        roots.push(PathBuf::from(common).join("MyTweakerStudio").join("mods"));
    }
    roots
}

pub fn is_managed_dll_path(path: &str) -> bool {
    if path.trim().is_empty() || path.starts_with(r"\\") || path.contains("..") {
        return false;
    }
    let p = Path::new(path);
    if !p.is_absolute() {
        return false;
    }
    if !p
        .extension()
        .and_then(|e| e.to_str())
        .is_some_and(|e| e.eq_ignore_ascii_case("dll"))
    {
        return false;
    }
    // Reject alternate data streams (colon outside drive prefix).
    let raw = path.replace('/', "\\");
    let after_root = if raw.len() >= 3 && raw.as_bytes()[1] == b':' {
        &raw[2..]
    } else {
        raw.as_str()
    };
    if after_root.contains(':') {
        return false;
    }
    if p.components().any(|c| matches!(c, Component::ParentDir)) {
        return false;
    }

    let normalized = raw.to_ascii_lowercase();
    let in_root = managed_dll_roots().iter().any(|root| {
        let mut r = root.to_string_lossy().replace('/', "\\").to_ascii_lowercase();
        if !r.ends_with('\\') {
            r.push('\\');
        }
        normalized.starts_with(&r)
    });
    if !in_root {
        return false;
    }

    // Refuse symlinks / reparse points along the path.
    const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x0400;
    let mut cur: Option<&Path> = Some(p);
    while let Some(node) = cur {
        if let Ok(meta) = fs::symlink_metadata(node) {
            #[cfg(windows)]
            {
                use std::os::windows::fs::MetadataExt;
                if meta.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0 {
                    return false;
                }
            }
            if meta.file_type().is_symlink() {
                return false;
            }
        }
        cur = node.parent();
    }
    true
}

fn extract_block(source: &str, tag: &str) -> String {
    let clean = tag.trim_matches('=');
    let open = format!("=={clean}==");
    let close = format!("==/{clean}==");

    let mut pos = 0usize;
    let bytes = source.as_bytes();
    let open_line_end = loop {
        let Some(rel) = source[pos..].find(&open) else {
            return String::new();
        };
        let idx = pos + rel;
        let line_start = source[..idx].rfind('\n').map(|i| i + 1).unwrap_or(0);
        let prefix = source[line_start..idx].trim();
        if prefix.starts_with("//") && prefix[2..].trim().is_empty() {
            let after = idx + open.len();
            break source[after..]
                .find('\n')
                .map(|n| after + n + 1)
                .unwrap_or(bytes.len());
        }
        pos = idx + open.len();
    };

    let mut end_search = open_line_end;
    let close_line_start = loop {
        let Some(rel) = source[end_search..].find(&close) else {
            return String::new();
        };
        let idx = end_search + rel;
        let line_start = source[..idx].rfind('\n').map(|i| i + 1).unwrap_or(0);
        let prefix = source[line_start..idx].trim();
        if prefix.starts_with("//") && prefix[2..].trim().is_empty() {
            break line_start;
        }
        end_search = idx + close.len();
    };

    source[open_line_end..close_line_start]
        .replace("\r\n", "\n")
        .split('\n')
        .map(|l| {
            let t = l.trim_start();
            if let Some(rest) = t.strip_prefix("//") {
                rest.strip_prefix(' ').unwrap_or(rest)
            } else {
                l
            }
        })
        .collect::<Vec<_>>()
        .join("\r\n")
        .trim()
        .to_string()
}

pub fn parse_windhawk_header(source: &str) -> WindhawkModHeader {
    let mut header = WindhawkModHeader {
        version: "1.0.0".to_string(),
        readme: extract_block(source, "WindhawkModReadme"),
        settings_yaml: extract_block(source, "WindhawkModSettings"),
        ..Default::default()
    };

    let meta = extract_block(source, "WindhawkMod");
    for raw in meta.lines() {
        let line = raw.trim().trim_start_matches('/').trim();
        if !line.starts_with('@') {
            continue;
        }
        let mut parts = line.splitn(2, |c: char| c == ' ' || c == '\t');
        let Some(key) = parts.next() else { continue };
        let Some(val) = parts.next() else { continue };
        let val = val.trim();
        if val.is_empty() {
            continue;
        }
        match key.to_ascii_lowercase().as_str() {
            "@name" => header.name = val.to_string(),
            "@description" => header.description = val.to_string(),
            "@version" => header.version = val.to_string(),
            "@author" => header.author = val.to_string(),
            "@include" => header.includes.push(val.to_string()),
            "@exclude" => header.excludes.push(val.to_string()),
            _ => {}
        }
    }
    header
}

fn strip_quotes(s: &str) -> String {
    s.trim().trim_matches(|c| c == '"' || c == '\'').to_string()
}

fn guess_type(val: &str) -> String {
    if val.eq_ignore_ascii_case("true") || val.eq_ignore_ascii_case("false") {
        "bool".to_string()
    } else if val.parse::<i32>().is_ok() {
        "int".to_string()
    } else {
        "string".to_string()
    }
}

pub fn parse_yaml_settings(yaml: &str) -> Vec<YamlSettingField> {
    let mut result: Vec<YamlSettingField> = Vec::new();
    if yaml.trim().is_empty() {
        return result;
    }

    let mut in_options = false;
    for raw in yaml.replace("\r\n", "\n").split('\n') {
        let trimmed_start = raw.trim_start();
        if trimmed_start.is_empty() || trimmed_start.starts_with('#') {
            continue;
        }
        let indent = raw.len() - trimmed_start.len();
        let line = raw.trim();

        if indent <= 2 && line.starts_with("- ") && line.contains(':') {
            if in_options && indent > 0 && !result.is_empty() {
                if let Some((k, v)) = line[2..].split_once(':') {
                    result.last_mut().unwrap().options.push(YamlOptionItem {
                        value: strip_quotes(k),
                        label: strip_quotes(v),
                    });
                }
                continue;
            }
            in_options = false;
            if let Some((k, v)) = line[2..].split_once(':') {
                let default_value = strip_quotes(v);
                let key = k.trim().to_string();
                let field_type = guess_type(&default_value);
                result.push(YamlSettingField {
                    display_name: key.clone(),
                    key,
                    description: String::new(),
                    field_type,
                    default_value,
                    options: Vec::new(),
                });
            }
        } else if indent == 0 && line.contains(':') && !line.starts_with('$') {
            in_options = false;
            if let Some((k, v)) = line.split_once(':') {
                let default_value = strip_quotes(v);
                let key = k.trim().to_string();
                let field_type = guess_type(&default_value);
                result.push(YamlSettingField {
                    display_name: key.clone(),
                    key,
                    description: String::new(),
                    field_type,
                    default_value,
                    options: Vec::new(),
                });
            }
        } else if let Some(current) = result.last_mut() {
            if let Some(rest) = line.strip_prefix("$name:") {
                in_options = false;
                current.display_name = strip_quotes(rest);
            } else if let Some(rest) = line.strip_prefix("$description:") {
                in_options = false;
                current.description = strip_quotes(rest);
            } else if line.starts_with("$options:") {
                in_options = true;
                current.field_type = "select".to_string();
            } else if in_options && line.starts_with("- ") && line.contains(':') {
                if let Some((k, v)) = line[2..].split_once(':') {
                    current.options.push(YamlOptionItem {
                        value: strip_quotes(k),
                        label: strip_quotes(v),
                    });
                }
            }
        }
    }

    result
}

pub fn compile_mod_source(mod_id: &str, source_code: &str, compiler_opts: &str) -> CompileResult {
    if !is_safe_identifier(mod_id) {
        return CompileResult {
            ok: false,
            message: "Недопустимый идентификатор мода.".to_string(),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    }
    let dir = mods_cache_dir();
    if let Err(e) = fs::create_dir_all(&dir) {
        return CompileResult {
            ok: false,
            message: format!("Не удалось создать папку кеша модов: {e}"),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    }
    let out_dll = dir.join(format!("{mod_id}.dll"));
    let out_dll_str = out_dll.to_string_lossy().to_string();
    if !is_managed_dll_path(&out_dll_str) {
        return CompileResult {
            ok: false,
            message: "The mod cache path is not a safe local directory.".to_string(),
            dll_path: String::new(),
            compiler_log: String::new(),
        };
    }
    compile_mod_cpp(source_code, mod_id, &out_dll_str, compiler_opts)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_windhawk_header_and_yaml() {
        let src = r#"
// ==WindhawkMod==
// @name Sample Safe Hook Mod
// @description Demo mod
// @version 1.2.0
// @author Seiiertags
// @include notepad.exe
// ==/WindhawkMod==
// ==WindhawkModSettings==
// - logMode: verbose
//   $name: Log Mode
//   $options:
//   - quiet: Quiet
//   - verbose: Verbose
// - flag: true
//   $name: Flag
// ==/WindhawkModSettings==
"#;
        let h = parse_windhawk_header(src);
        assert_eq!(h.name, "Sample Safe Hook Mod");
        assert_eq!(h.includes, vec!["notepad.exe"]);
        let yaml = parse_yaml_settings(&h.settings_yaml);
        assert_eq!(yaml.len(), 2);
        assert_eq!(yaml[0].field_type, "select");
        assert_eq!(yaml[0].options.len(), 2);
        assert_eq!(yaml[1].field_type, "bool");
    }

    #[test]
    fn managed_dll_path_rejects_traversal_and_ads() {
        assert!(!is_managed_dll_path(r"C:\Temp\evil.dll"));
        assert!(!is_managed_dll_path(r"\\server\share\mod.dll"));
        let cache = mods_cache_dir().join("safe.dll");
        assert!(is_managed_dll_path(&cache.to_string_lossy()));
        let bad_ads = format!("{}:stream", cache.to_string_lossy());
        assert!(!is_managed_dll_path(&bad_ads));
    }
}
