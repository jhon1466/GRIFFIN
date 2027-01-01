// Per-account local switches: damage 1, concealment 2, KO 4, full magazine 8,
// stamina 16, no weight slowdown 32. Legacy single-byte presets remain readable.
use std::{fs, io, path::Path};

fn read(path: &Path) -> Result<u8, String> {
    let bytes = match fs::read(path) {
        Ok(v) => v,
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(0),
        Err(e) => return Err(e.to_string()),
    };
    Ok(match bytes.as_slice() {
        b"1" => 3,
        b"2" => 7,
        [b'F', a, b] if a.is_ascii_digit() && b.is_ascii_digit() => {
            let n = (a - b'0') * 10 + (b - b'0');
            if n < 64 { n } else { 0 }
        }
        _ => 0,
    })
}

pub(crate) fn setting(root: &Path, uid: u32, flag: Option<u8>, enabled: Option<bool>) -> Result<u8, String> {
    if uid == 0 {
        return Err("Invalid UID".into());
    }
    let dir = root.join("darkov-story");
    let path = dir.join(format!("{uid}.mode"));
    static LOCK: std::sync::Mutex<()> = std::sync::Mutex::new(());
    let _guard = LOCK.lock().map_err(|_| "Busy".to_string())?;
    let old = read(&path)?;
    let value = match (flag, enabled) {
        (None, None) => return Ok(old),
        (Some(bit), Some(on)) if bit.is_power_of_two() && bit <= 32 =>
            if on { old | bit } else { old & !bit },
        _ => return Err("Invalid switch".into()),
    };
    fs::create_dir_all(&dir).map_err(|e|e.to_string())?;
    let tmp = dir.join(format!("{uid}.{}.tmp", std::process::id()));
    fs::write(&tmp, format!("F{value:02}")).map_err(|e|e.to_string())?;
    if let Err(e) = fs::rename(&tmp, &path) {
        let _ = fs::remove_file(&tmp);
        return Err(e.to_string());
    }
    read(&path)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn all_combinations_and_legacy() {
        let root = std::env::temp_dir().join(format!("story-six-{}",std::process::id()));
        let set = |bit,on| setting(&root,7,Some(bit),Some(on));
        let get = |uid| setting(&root,uid,None,None).unwrap();
        assert!(setting(&root,0,None,None).is_err());
        assert!(setting(&root,7,Some(1),None).is_err());
        for bad in [0,3,64,65,255] {assert!(set(bad,true).is_err());}
        assert_eq!(get(7),0);
        let p = root.join("darkov-story/7.mode");
        for n in 0..64u8 {
            for bit in [1,2,4,8,16,32] {
                let old=get(7);
                let new=set(bit,n&bit!=0).unwrap();
                assert_eq!(old & !bit, new & !bit);
            }
            assert_eq!(get(7),n);
            assert_eq!(get(8),0);
            assert_eq!(fs::read_to_string(&p).unwrap(),format!("F{n:02}"));
        }
        for (s,n) in [("1",3),("2",7),("0",0),("F64",0),("Fxx",0),("21",0),("F01junk",0)] {
            fs::write(&p,s).unwrap();
            assert_eq!(get(7),n);
        }
        fs::write(&p,"2").unwrap();
        assert_eq!(set(2,false),Ok(5));
        fs::remove_file(p).unwrap();
    }
}
