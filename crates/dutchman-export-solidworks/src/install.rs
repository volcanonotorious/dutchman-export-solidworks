//! `install-addin`: Dutchman calls this on every exporter module. It runs `install.ps1`, which a release ships beside
//! this program. The script compiles the add-in against the SolidWorks on this computer.

use std::path::{Path, PathBuf};
use std::process::Command;

const SCRIPT: &str = "install.ps1";

/// The script in the program's own folder.
fn script_in(folder: &Path) -> Result<PathBuf, String> {
    let script = folder.join(SCRIPT);
    if script.is_file() {
        return Ok(script);
    }
    Err(format!(
        "{SCRIPT} was not found next to this program; use the release package."
    ))
}

/// Install the add-in. `Err` is one sentence that says why nothing was installed.
pub fn install_addin(app_dir: Option<&Path>) -> Result<PathBuf, String> {
    let exe =
        std::env::current_exe().map_err(|e| format!("this program's folder is unknown: {e}"))?;
    let script = script_in(exe.parent().unwrap_or(Path::new(".")))?;
    if !cfg!(target_os = "windows") {
        return Err("SolidWorks runs on Windows only.".to_string());
    }
    let destination = match app_dir {
        Some(dir) => dir.to_path_buf(),
        None => PathBuf::from(
            std::env::var_os("ProgramFiles").ok_or("the ProgramFiles folder is not set")?,
        )
        .join("Dutchman")
        .join("export-solidworks"),
    };
    let run = Command::new("powershell")
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(&script)
        .arg("-Destination")
        .arg(&destination)
        .output()
        .map_err(|e| format!("PowerShell did not start: {e}"))?;
    if run.status.success() {
        return Ok(destination);
    }
    Err(reason(&String::from_utf8_lossy(&run.stdout)))
}

/// The script's last line says why it failed.
fn reason(printed: &str) -> String {
    printed
        .lines()
        .map(str::trim)
        .rfind(|line| !line.is_empty())
        .unwrap_or("the installer gave no reason")
        .to_string()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_last_line_is_the_reason() {
        assert_eq!(
            reason("using x.dll\r\nNot installed: SolidWorks is running.\r\n\r\n"),
            "Not installed: SolidWorks is running."
        );
        assert_eq!(reason(" \n"), "the installer gave no reason");
    }

    #[test]
    fn a_missing_script_is_named() {
        let why = script_in(Path::new("no-such-folder")).unwrap_err();
        assert!(why.contains(SCRIPT), "{why}");
    }
}
