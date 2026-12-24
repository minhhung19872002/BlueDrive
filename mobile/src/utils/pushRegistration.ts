/**
 * Tells the server a phone's push token once. Asking the system for the token also calls the token listener (expo-notifications), so a
 * listener that asked again would never end. A token that could not be sent is sent again the next time it is given.
 */
export function tokenSender(send: (token: string) => Promise<unknown>): (token: string) => Promise<void> {
  let last: string | null = null;
  return async (token) => {
    if (token === last) return;
    last = token;
    try {
      await send(token);
    } catch (e) {
      if (last === token) last = null;
      throw e;
    }
  };
}
