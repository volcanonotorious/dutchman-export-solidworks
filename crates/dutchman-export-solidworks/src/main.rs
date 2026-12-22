//! The Dutchman cad-exporter module program for SolidWorks.
//!
//! Subcommands: `info`, `install-addin`, `open-docs`, `emit`, `validate`.

mod install;
mod validate;

use clap::{Parser, Subcommand};
use serde_json::{json, Value};
use std::path::{Path, PathBuf};
use std::process::{Command, ExitCode};

const HOMEPAGE: &str = "https://github.com/dutchman-cad/dutchman-export-solidworks";

#[derive(Parser)]
#[command(
    name = "dutchman-export-solidworks",
    version,
    about = "Export a SolidWorks feature history to a SolidCraft command script"
)]
struct Cli {
    #[command(subcommand)]
    command: Cmd,
}

#[derive(Subcommand)]
enum Cmd {
    /// Print what this module is (Dutchman reads this).
    Info {
        #[arg(long)]
        json: bool,
    },
    /// Install the SolidWorks add-in.
    InstallAddin {
        /// Install into this folder.
        #[arg(long)]
        app_dir: Option<PathBuf>,
        #[arg(long)]
        json: bool,
    },
    /// Open the project homepage.
    OpenDocs,
    /// Turn a model file into a SolidCraft command script.
    Emit {
        model: PathBuf,
        #[arg(short = 'o', long = "output")]
        output: PathBuf,
        /// SolidCraft executable selection retained for compatibility; build probes its schema.
        #[arg(long)]
        solidcraft_cli: Option<PathBuf>,
    },
    /// Build a script and apply placement visibility.
    Build {
        script: PathBuf,
        #[arg(short, long)]
        output: PathBuf,
        #[arg(long)]
        solidcraft_cli: Option<PathBuf>,
    },
    /// Build a script in SolidCraft and compare each body with the model.
    Validate {
        model: PathBuf,
        script: PathBuf,
        /// Path to solidcraft-cli (default: $SOLIDCRAFT_CLI, then PATH).
        #[arg(long)]
        solidcraft_cli: Option<PathBuf>,
    },
}

fn info() -> Value {
    json!({
        "schema": "dutchman.module-info/1",
        "name": "export-solidworks",
        "kind": "cad-exporter",
        "interface": 1,
        "version": env!("CARGO_PKG_VERSION"),
        "app": "solidworks",
        "title": "SolidWorks exporter",
        "author": "Dutchman contributors",
        "homepage": HOMEPAGE,
        "license": "Apache-2.0",
    })
}

fn read_json(path: &Path) -> Result<Value, String> {
    let text = std::fs::read_to_string(path)
        .map_err(|e| format!("cannot read {}: {e}", path.display()))?;
    serde_json::from_str(&text).map_err(|e| format!("{} is not valid JSON: {e}", path.display()))
}

fn run_emit(model: &Path, output: &Path, _cli: Option<PathBuf>) -> Result<(), String> {
    let model = read_json(model)?;
    let emitted = solidcraft_emit::emit(&model)?;
    for note in &emitted.infos {
        eprintln!("warning: {note}");
    }
    for w in &emitted.warnings {
        eprintln!("warning: {w}");
    }
    let mut text = serde_json::to_string_pretty(&emitted.script).map_err(|e| e.to_string())?;
    text.push('\n');
    std::fs::write(output, text).map_err(|e| format!("cannot write {}: {e}", output.display()))
}

fn run_build(script: &Path, output: &Path, cli: Option<PathBuf>) -> Result<(), String> {
    let cli = cli
        .or_else(|| std::env::var_os("SOLIDCRAFT_CLI").map(PathBuf::from))
        .unwrap_or_else(|| PathBuf::from("solidcraft-cli"));
    let input = read_json(script)?;
    let visibility = input.get("occurrence_visibility");
    let supports_paths = visibility.is_some()
        && Command::new(&cli)
            .args(["commands", "--id", "browser.visibility"])
            .output()
            .ok()
            .filter(|out| out.status.success())
            .and_then(|out| serde_json::from_slice::<Value>(&out.stdout).ok())
            .is_some_and(|schema| schema["input"]["properties"].get("paths").is_some());
    let run = |path: &Path, second: bool, results: bool| -> Result<Value, String> {
        let mut command = Command::new(&cli);
        command.arg("run").arg(path);
        if second {
            command.arg("--in").arg(output);
        }
        command.arg("--save").arg(output).arg("--quiet");
        if results {
            command.arg("--results");
        }
        let done = command.output().map_err(|e| e.to_string())?;
        if !done.status.success() {
            return Err(format!(
                "SolidCraft could not build the design: {}",
                String::from_utf8_lossy(&done.stderr).trim()
            ));
        }
        if results {
            serde_json::from_slice(&done.stdout)
                .map_err(|e| format!("invalid SolidCraft results: {e}"))
        } else {
            Ok(Value::Null)
        }
    };
    if supports_paths {
        let visibility = visibility.unwrap();
        let commands = input["commands"].as_array().ok_or("missing commands")?;
        let index = |key: &str| -> Result<usize, String> {
            visibility[key]
                .as_u64()
                .and_then(|n| usize::try_from(n).ok())
                .ok_or_else(|| format!("invalid visibility {key}"))
        };
        let start = index("fallback_start")?;
        let end = index("fallback_end")?;
        if start > end || end > commands.len() {
            return Err("invalid fallback range".into());
        }
        let build: Vec<_> = commands[..start]
            .iter()
            .chain(&commands[end..])
            .cloned()
            .collect();
        let write = |suffix: &str, value: Value| -> Result<PathBuf, String> {
            let path = PathBuf::from(format!("{}.{suffix}.json", script.display()));
            std::fs::write(
                &path,
                serde_json::to_string_pretty(&value).map_err(|e| e.to_string())?,
            )
            .map_err(|e| e.to_string())?;
            Ok(path)
        };
        let build_path = write("build", json!({"commands":build}))?;
        let results = run(&build_path, false, true)?;
        let mut paths = Vec::new();
        for placement in visibility["placements"]
            .as_array()
            .ok_or("missing placements")?
        {
            let i = placement
                .as_u64()
                .and_then(|n| usize::try_from(n).ok())
                .ok_or("invalid placement")?;
            if i >= start {
                return Err("placement must precede fallback commands".into());
            }
            let occurrence = results[i]
                .get("occurrence")
                .filter(|v| !v.is_null())
                .ok_or("missing occurrence in build results")?;
            paths.push(json!([occurrence]));
        }
        let mut hides = visibility["body_hides"]
            .as_array()
            .ok_or("missing body hides")?
            .clone();
        hides
            .push(json!({"command":"browser.visibility","params":{"paths":paths,"visible":false}}));
        let hide_path = write("visibility", json!({"commands":hides}))?;
        run(&hide_path, true, false)?;
    } else {
        run(script, false, false)?;
    }
    Ok(())
}

fn open_docs() -> Result<(), String> {
    let status = if cfg!(target_os = "windows") {
        Command::new("cmd")
            .args(["/C", "start", "", HOMEPAGE])
            .status()
    } else if cfg!(target_os = "macos") {
        Command::new("open").arg(HOMEPAGE).status()
    } else {
        Command::new("xdg-open").arg(HOMEPAGE).status()
    };
    match status {
        Ok(s) if s.success() => Ok(()),
        Ok(s) => Err(format!("could not open {HOMEPAGE} ({s})")),
        Err(e) => Err(format!("could not open {HOMEPAGE}: {e}")),
    }
}

fn run() -> Result<ExitCode, String> {
    let cli = Cli::parse();
    match cli.command {
        Cmd::Info { json: as_json } => {
            if as_json {
                println!("{}", info());
            } else {
                let i = info();
                println!(
                    "{} {} ({})",
                    i["title"].as_str().unwrap_or(""),
                    i["version"].as_str().unwrap_or(""),
                    HOMEPAGE
                );
            }
            Ok(ExitCode::SUCCESS)
        }
        Cmd::InstallAddin {
            app_dir,
            json: as_json,
        } => {
            let result = install::install_addin(app_dir.as_deref());
            let report = match &result {
                Ok(path) => json!({"installed": true, "path": path.display().to_string()}),
                Err(reason) => json!({"installed": false, "reason": reason}),
            };
            if as_json {
                println!("{report}");
            } else {
                match result {
                    Ok(path) => println!("Installed the add-in to {}", path.display()),
                    Err(reason) => println!("Not installed: {reason}"),
                }
            }
            Ok(ExitCode::SUCCESS)
        }
        Cmd::OpenDocs => {
            open_docs()?;
            Ok(ExitCode::SUCCESS)
        }
        Cmd::Emit {
            model,
            output,
            solidcraft_cli,
        } => {
            run_emit(&model, &output, solidcraft_cli)?;
            Ok(ExitCode::SUCCESS)
        }
        Cmd::Build {
            script,
            output,
            solidcraft_cli,
        } => {
            run_build(&script, &output, solidcraft_cli)?;
            Ok(ExitCode::SUCCESS)
        }
        Cmd::Validate {
            model,
            script,
            solidcraft_cli,
        } => {
            let report = validate::run(&model, &script, solidcraft_cli.as_deref())?;
            println!(
                "{}",
                serde_json::to_string_pretty(&report.json).map_err(|e| e.to_string())?
            );
            Ok(if report.ok {
                ExitCode::SUCCESS
            } else {
                ExitCode::from(1)
            })
        }
    }
}

fn main() -> ExitCode {
    match run() {
        Ok(code) => code,
        Err(message) => {
            eprintln!("error: {message}");
            ExitCode::from(2)
        }
    }
}
