use sha2::{Digest, Sha256};

const PASSWORD_SALT: &str = "MTS-SALT::";

/// Computes the deterministic SHA-256 hex digest matching legacy local accounts.
pub fn hash_password(raw: &str) -> String {
    if raw.is_empty() {
        return String::new();
    }
    let mut hasher = Sha256::new();
    hasher.update(PASSWORD_SALT.as_bytes());
    hasher.update(raw.as_bytes());
    let digest = hasher.finalize();
    bytes_to_hex_lower(&digest)
}

pub fn bytes_to_hex_lower(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789abcdef";
    let mut out = String::with_capacity(bytes.len() * 2);
    for &b in bytes {
        out.push(HEX[(b >> 4) as usize] as char);
        out.push(HEX[(b & 0x0f) as usize] as char);
    }
    out
}

pub fn bytes_to_hex_upper(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    let mut out = String::with_capacity(bytes.len() * 2);
    for &b in bytes {
        out.push(HEX[(b >> 4) as usize] as char);
        out.push(HEX[(b & 0x0f) as usize] as char);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hash_password_empty_returns_empty() {
        assert_eq!(hash_password(""), "");
    }

    #[test]
    fn hash_password_is_deterministic_lowercase_sha256() {
        let h1 = hash_password("secret");
        let h2 = hash_password("secret");
        assert_eq!(h1, h2);
        assert_eq!(h1.len(), 64);
        assert!(h1.chars().all(|c| c.is_ascii_hexdigit() && !c.is_ascii_uppercase()));
    }
}
