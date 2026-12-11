// Polls the parent pid. When the parent changes (the host died), onOrphan runs once.
export function startParentWatcher({ intervalMs = 500, getPpid = () => process.ppid, onOrphan }) {
  const initial = getPpid();
  let fired = false;
  const timer = setInterval(() => {
    if (!fired && getPpid() !== initial) {
      fired = true;
      clearInterval(timer);
      onOrphan();
    }
  }, intervalMs);
  return { stop: () => clearInterval(timer) };
}

/**
 * The request names the host process (hostPid). True when it is still our parent. Without hostPid no check is done
 * (there is no rule on a fixed parent pid: a container may run the host as pid 1).
 */
export function verifyHost({ hostPid, getPpid = () => process.ppid }) {
  return hostPid === undefined || getPpid() === hostPid;
}
