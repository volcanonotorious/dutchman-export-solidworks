//! Runs the built program the way Dutchman does.

use serde_json::Value;
use std::path::PathBuf;
use std::process::Command;

const MODELS: [&str; 5] = [
    "box",
    "revolve",
    "box_fillet",
    "box_hole",
    "box_counterbore",
];

fn bin() -> Command {
    Command::new(env!("CARGO_BIN_EXE_dutchman-export-solidworks"))
}

fn repo_root() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../..")
}

#[test]
fn info_matches_the_module_contract() {
    let out = bin().args(["info", "--json"]).output().expect("run");
    assert!(out.status.success());
    let v: Value = serde_json::from_slice(&out.stdout).expect("json");
    assert_eq!(v["schema"], "dutchman.module-info/1");
    assert_eq!(v["name"], "export-solidworks");
    assert_eq!(v["kind"], "cad-exporter");
    assert_eq!(v["interface"], 1);
    assert_eq!(v["version"], env!("CARGO_PKG_VERSION"));
    assert_eq!(v["app"], "solidworks");
    assert_eq!(v["title"], "SolidWorks exporter");
    assert_eq!(v["author"], "Dutchman contributors");
    assert_eq!(
        v["homepage"],
        "https://github.com/dutchman-cad/dutchman-export-solidworks"
    );
    assert_eq!(v["license"], "Apache-2.0");
}

#[test]
fn install_addin_without_the_release_package_says_so() {
    let out = bin()
        .args(["install-addin", "--json"])
        .output()
        .expect("run");
    assert!(out.status.success());
    let v: Value = serde_json::from_slice(&out.stdout).expect("json");
    assert_eq!(v["installed"], false);
    assert!(v["reason"]
        .as_str()
        .is_some_and(|r| r.contains("install.ps1")));
}

#[test]
fn emit_writes_a_script_for_every_model() {
    let dir = tempfile::tempdir().expect("tempdir");
    for name in MODELS {
        let model = repo_root().join(format!("tests/models/{name}.json"));
        let out_path = dir.path().join(format!("{name}.solidcraft.json"));
        let status = bin()
            .arg("emit")
            .arg(&model)
            .arg("-o")
            .arg(&out_path)
            .status()
            .expect("run");
        assert!(status.success(), "{name}");
        let v: Value =
            serde_json::from_str(&std::fs::read_to_string(&out_path).expect("read")).expect("json");
        assert!(
            v["commands"].as_array().is_some_and(|c| !c.is_empty()),
            "{name}"
        );
    }
}

/// Needs SolidCraft: set SOLIDCRAFT_CLI to a solidcraft-cli binary.
#[test]
fn emitted_scripts_validate_against_solidcraft() {
    let Ok(cli) = std::env::var("SOLIDCRAFT_CLI") else {
        eprintln!("SOLIDCRAFT_CLI is not set; skipping");
        return;
    };
    let dir = tempfile::tempdir().expect("tempdir");
    for name in MODELS {
        let model = repo_root().join(format!("tests/models/{name}.json"));
        let script = dir.path().join(format!("{name}.solidcraft.json"));
        let status = bin()
            .arg("emit")
            .arg(&model)
            .arg("-o")
            .arg(&script)
            .status()
            .expect("run emit");
        assert!(status.success(), "{name}: emit");
        let out = bin()
            .arg("validate")
            .arg(&model)
            .arg(&script)
            .arg("--solidcraft-cli")
            .arg(&cli)
            .output()
            .expect("run validate");
        assert!(
            out.status.success(),
            "{name}: validate failed:\n{}",
            String::from_utf8_lossy(&out.stdout)
        );
    }
}

/// The shape addin/core writes for a part whose features are listed but not read.
#[test]
fn a_listed_feature_is_left_out_with_its_reason() {
    let model = serde_json::json!({
        "schema": "dutchman-export.model/1",
        "source": {"app": "solidworks", "app_version": "35.0.0", "document": "Part1", "configuration": "Default"},
        "units": "mm",
        "parameters": [{"name": "Wall", "kind": "user", "expression": "3 mm", "unit": "mm", "quantity": "length", "value": 3}],
        "timeline": [{
            "id": "t1", "name": "Boss-Extrude1", "kind": "unsupported", "suppressed": false,
            "fusion_type": "Extrusion", "source_type": "Extrusion", "reason": "not read yet"
        }],
        "bodies": [], "warnings": []
    });
    let emitted = solidcraft_emit::emit(&model).expect("emit");
    assert_eq!(emitted.script["commands"].as_array().map(Vec::len), Some(1));
    assert_eq!(emitted.script["commands"][0]["command"], "parameters.add");
    assert!(emitted.warnings[0].contains("Boss-Extrude1: Extrusion: not read yet"));
}

#[test]
fn unsupported_source_values_do_not_change_emission() {
    let mut model: Value = serde_json::from_str(
        &std::fs::read_to_string(repo_root().join("tests/models/box.json")).expect("model"),
    )
    .expect("json");
    let refused = serde_json::json!({
        "id": "refused", "name": "Flange", "kind": "unsupported",
        "suppressed": false, "fusion_type": "FlangeFeature",
        "source_type": "FlangeFeature", "reason": "unverified attachment"
    });
    model["timeline"]
        .as_array_mut()
        .expect("timeline")
        .push(refused);
    let plain = solidcraft_emit::emit(&model).expect("plain");
    let values = serde_json::json!({
        "replayable": false, "height_mm": 12, "unread": ["angle_deg: unavailable"]
    });
    model["timeline"]
        .as_array_mut()
        .unwrap()
        .last_mut()
        .unwrap()["source_values"] = values;
    let observed = solidcraft_emit::emit(&model).expect("observed");
    assert_eq!(plain.script, observed.script);
    assert_eq!(plain.warnings, observed.warnings);
    assert_eq!(plain.infos, observed.infos);
}

#[test]
fn a_refused_loft_keeps_its_sketch_in_the_script() {
    let mut model: Value = serde_json::from_str(
        &std::fs::read_to_string(repo_root().join("tests/models/box.json")).expect("model"),
    )
    .expect("json");
    let plain = solidcraft_emit::emit(&model).expect("plain");
    let timeline = model["timeline"].as_array_mut().expect("timeline");
    let mut sketch = timeline
        .iter()
        .find(|item| item["kind"] == "sketch")
        .expect("sketch")
        .clone();
    sketch["id"] = "loft-section".into();
    sketch["name"] = "Loft section".into();
    timeline.push(sketch);
    timeline.push(serde_json::json!({
        "id": "refused", "name": "Refused loft", "kind": "unsupported",
        "suppressed": false, "fusion_type": "LoftFeature",
        "source_type": "LoftFeature", "reason": "unequal sections",
        "source_values": {"replayable": false, "sections": [{"sketch": "loft-section"}]}
    }));
    let text = |script| serde_json::to_string(script).expect("script");
    let with_sketch = solidcraft_emit::emit(&model).expect("with sketch");
    assert!(!text(&plain.script).contains("Loft section"));
    assert!(text(&with_sketch.script).contains("Loft section"));
    assert!(!text(&with_sketch.script).contains("Refused loft"));
}
