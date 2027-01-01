//! Test-only JSONL proxy: reject one valid condition configuration while parked.
use std::io::{self, BufRead, Write};
use std::process::{Command, Stdio};

fn main() -> io::Result<()> {
    let executable = std::env::var_os("CARDWIRTH_TEST_REAL_ENGINE").expect("test engine");
    let mut child = Command::new(executable).stdin(Stdio::piped()).stdout(Stdio::piped()).spawn()?;
    let mut input = child.stdin.take().unwrap();
    let mut output = io::BufReader::new(child.stdout.take().unwrap());
    let mut stdout = io::stdout().lock();
    let mut parked = false;
    let mut rejected = false;
    for line in io::stdin().lock().lines() {
        let line = line?;
        if parked && !rejected && line.contains("\"command\":\"debug_step\"")
            && line.contains("\"debug_action\":\"configure\"") && line.contains("\"name\":\"Probe\"") {
            rejected = true;
            writeln!(stdout, "{}", r#"{"version":1,"error":"debug step: injected invalid conditions","error_code":"debug_step.rejected","error_args":{}}"#)?;
            stdout.flush()?;
            continue;
        }
        writeln!(input, "{line}")?;
        input.flush()?;
        let mut reply = String::new();
        if output.read_line(&mut reply)? == 0 { break; }
        if reply.contains("\"phase\":\"debug_paused\"") { parked = true; }
        else if line.contains("\"debug_action\":\"continue\"") && reply.contains("\"result\"") { parked = false; }
        stdout.write_all(reply.as_bytes())?;
        stdout.flush()?;
    }
    drop(input);
    child.wait()?;
    Ok(())
}
