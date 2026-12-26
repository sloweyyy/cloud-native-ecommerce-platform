async function main() {
  const { AUTH_CALLBACK_PATH, authSession } = await import('./auth/session');

  // The silent sign-in after a reload loads this page in a hidden iframe. It
  // only has to hand over the response, so the app does not start there.
  if (
    window.parent !== window &&
    window.location.pathname === AUTH_CALLBACK_PATH
  ) {
    await authSession.handleSilentCallback();
    return;
  }

  void authSession.start();
  await import('./bootstrap');
}

main().catch((error) => console.error('The app could not start:', error));
