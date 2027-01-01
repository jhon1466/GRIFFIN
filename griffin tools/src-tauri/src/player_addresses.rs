//! The address a player types is independent of the GM API URL.
use serde::Serialize;
use std::net::Ipv4Addr;

#[derive(Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub(crate) struct PlayerAddresses {
    pub lan: Vec<String>,
    pub tailscale: Vec<String>,
}

fn shared(ip: Ipv4Addr) -> bool {
    matches!(ip.octets(), [100, 64..=127, _, _])
}

/// Empty fields return to automatic selection. Reject swapped networks.
pub(crate) fn manual(raw: &str, vpn: bool) -> Result<Option<String>, String> {
    let value = raw.trim();
    if value.is_empty() {
        return Ok(None);
    }
    let err = if vpn {
        "invalid-tailscale"
    } else {
        "invalid-lan"
    };
    let ip = value.parse::<Ipv4Addr>().map_err(|_| err.to_string())?;
    let matches_route = if vpn { shared(ip) } else { ip.is_private() };
    if matches_route {
        Ok(Some(ip.to_string()))
    } else {
        Err(err.to_string())
    }
}

#[derive(Default)]
struct Candidates {
    lan: Vec<(bool, bool, u32, Ipv4Addr)>,
    tailscale: Vec<Ipv4Addr>,
}

impl Candidates {
    fn add(
        &mut self,
        ip: Ipv4Addr,
        is_tail: bool,
        gateway: bool,
        wired_or_wifi: bool,
        metric: u32,
    ) {
        if is_tail && shared(ip) {
            self.tailscale.push(ip);
        } else if !is_tail && ip.is_private() {
            // Prefer an interface with a gateway over a host-only virtual adapter.
            self.lan.push((!gateway, !wired_or_wifi, metric, ip));
        }
    }

    fn finish(mut self) -> PlayerAddresses {
        self.lan.sort_unstable();
        self.tailscale.sort_unstable();
        self.tailscale.dedup();
        let mut result = PlayerAddresses::default();
        for (_, _, _, ip) in self.lan {
            let s = ip.to_string();
            if !result.lan.contains(&s) {
                result.lan.push(s);
            }
        }
        result.tailscale = self.tailscale.iter().map(Ipv4Addr::to_string).collect();
        result
    }
}

#[cfg(windows)]
pub(crate) fn detect() -> PlayerAddresses {
    use std::mem::size_of;
    use windows_sys::Win32::{
        Foundation::{ERROR_BUFFER_OVERFLOW, NO_ERROR},
        NetworkManagement::{IpHelper::*, Ndis::IfOperStatusUp},
        Networking::WinSock::{IpDadStatePreferred, AF_INET, SOCKADDR_IN},
    };

    // Both names are NUL-terminated strings owned by GetAdaptersAddresses.
    unsafe fn is_tail_name(p: *const u16) -> bool {
        if p.is_null() {
            return false;
        }
        let mut len = 0;
        while len < 256 && unsafe { *p.add(len) } != 0 {
            len += 1;
        }
        String::from_utf16_lossy(unsafe { std::slice::from_raw_parts(p, len) })
            .to_ascii_lowercase()
            .contains("tailscale")
    }

    let flags = GAA_FLAG_INCLUDE_GATEWAYS
        | GAA_FLAG_SKIP_ANYCAST
        | GAA_FLAG_SKIP_MULTICAST
        | GAA_FLAG_SKIP_DNS_SERVER;
    let mut size = 15 * 1024u32;
    for _ in 0..3 {
        // Use a typed allocation for alignment. All pointers are consumed while this
        // successful call's backing buffer is alive, and never stored in app state.
        let count = (size as usize).div_ceil(size_of::<IP_ADAPTER_ADDRESSES_LH>());
        let mut buf = vec![IP_ADAPTER_ADDRESSES_LH::default(); count];
        let status = unsafe {
            GetAdaptersAddresses(
                AF_INET as u32,
                flags,
                std::ptr::null(),
                buf.as_mut_ptr(),
                &mut size,
            )
        };
        if status == ERROR_BUFFER_OVERFLOW {
            continue;
        }
        if status != NO_ERROR {
            break;
        }
        let mut out = Candidates::default();
        let mut ptr = buf.as_ptr();
        unsafe {
            while let Some(nic) = ptr.as_ref() {
                ptr = nic.Next;
                if nic.OperStatus != IfOperStatusUp {
                    continue;
                }
                let tail = is_tail_name(nic.FriendlyName) || is_tail_name(nic.Description);
                let lan = matches!(nic.IfType, IF_TYPE_ETHERNET_CSMACD | IF_TYPE_IEEE80211);
                let mut u = nic.FirstUnicastAddress;
                while let Some(entry) = u.as_ref() {
                    u = entry.Next;
                    let a = &entry.Address;
                    if entry.DadState != IpDadStatePreferred
                        || a.lpSockaddr.is_null()
                        || a.iSockaddrLength < size_of::<SOCKADDR_IN>() as i32
                    {
                        continue;
                    }
                    let sa = &*a.lpSockaddr.cast::<SOCKADDR_IN>();
                    if sa.sin_family != AF_INET {
                        continue;
                    }
                    let ip = Ipv4Addr::from(sa.sin_addr.S_un.S_addr.to_ne_bytes());
                    out.add(
                        ip,
                        tail,
                        !nic.FirstGatewayAddress.is_null(),
                        lan,
                        nic.Ipv4Metric,
                    );
                }
            }
        }
        return out.finish();
    }
    PlayerAddresses::default()
}

#[cfg(not(windows))]
pub(crate) fn detect() -> PlayerAddresses {
    PlayerAddresses::default()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn address_ranges_and_reset() {
        for a in ["10.0.5.1", "172.16.1.1", "172.31.0.7", "192.168.0.16"] {
            assert_eq!(manual(a, false).unwrap().as_deref(), Some(a));
            assert!(manual(a, true).is_err());
        }
        for a in ["100.64.0.1", "100.127.255.254"] {
            assert_eq!(manual(a, true).unwrap().as_deref(), Some(a));
            assert!(manual(a, false).is_err());
        }
        for a in [
            "172.32.0.1",
            "127.0.0.1",
            "100.128.0.1",
            "100.63.1.2",
            "100.88.9.256",
            "https://test",
            "192.168.1.2:80",
            "0.0.0.0",
            "::1",
        ] {
            for v in [false, true] {
                assert!(manual(a, v).is_err());
            }
        }
        assert_eq!(manual(" ", true).unwrap(), None);
    }
    #[test]
    fn active_lan_first_and_no_carrier_nat_as_vpn() {
        let mut c = Candidates::default();
        for (s, tail, gw, m) in [
            ("100.80.0.7", false, true, 5),
            ("100.80.0.4", true, false, 4),
            ("192.168.4.5", false, true, 60),
            ("172.18.6.1", false, false, 1),
            ("192.168.4.5", false, true, 80),
        ] {
            c.add(s.parse().unwrap(), tail, gw, true, m);
        }
        let v = c.finish();
        assert_eq!(v.lan, ["192.168.4.5", "172.18.6.1"]);
        assert_eq!(v.tailscale, ["100.80.0.4"]);
    }
    #[test]
    fn list_local_interfaces_without_printing_addresses() {
        let a = detect();
        // A developer may supply the expected local IPs without logging them.
        for (key, addresses) in [
            ("TEST_PRIMARY_LAN", &a.lan),
            ("TEST_PRIMARY_TAILSCALE", &a.tailscale),
        ] {
            if let Ok(expected) = std::env::var(key) {
                assert!(
                    addresses.first() == Some(&expected),
                    "unexpected primary address for {key}"
                );
            }
        }
        println!(
            "adapter candidates: {} LAN, {} Tailscale",
            a.lan.len(),
            a.tailscale.len()
        );
        assert!(a.lan.iter().all(|s| manual(s, false).is_ok()));
        assert!(a.tailscale.iter().all(|s| manual(s, true).is_ok()));
    }
}
