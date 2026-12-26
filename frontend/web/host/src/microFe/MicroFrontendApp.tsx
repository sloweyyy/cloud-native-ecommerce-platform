/**
 * Generic Micro Frontend Loader
 *
 * Dynamically loads and renders micro frontends based on route parameters.
 * Uses Module Federation runtime to load remote modules at runtime.
 *
 * Architecture:
 * - Host doesn't know about specific micro frontends
 * - Reads app name from route params (/:appName/*)
 * - Looks up config from registry
 * - Dynamically loads remote module
 * - Injects into DOM container
 *
 * Pattern adapted from console-ui WebKitMicroApp implementation.
 */

import { init, loadRemote } from '@module-federation/runtime';
import { Spin } from 'antd';
import React, { useEffect, useId, useLayoutEffect, useState } from 'react';
import { useParams, useNavigate } from 'react-router';
import {
  getMicroFrontendConfig,
  type MicroFrontendConfig,
} from '../config/microFrontendRegistry';
import { getRemoteUrl } from '../helpers/environment';
import { ErrorBoundary, ErrorBoundaryFallback } from './ErrorBoundary';
import { useAppConfig } from '../context/AppConfigContext';

interface RemoteModule {
  inject: (elementId: string, props?: unknown) => void;
  unmount: (elementId: string) => void;
}

async function loadRemoteModule({
  remoteName,
  exposedModule,
  urls,
}: MicroFrontendConfig): Promise<RemoteModule> {
  init({
    // Must match the name in module-federation.config.ts.
    name: 'host',
    remotes: [
      { name: remoteName, entry: `${getRemoteUrl(urls)}/remoteEntry.js` },
    ],
  });

  // For example 'store/ConsoleMicroApp'.
  const module = await loadRemote<{ default: RemoteModule }>(
    `${remoteName}/${exposedModule}`
  );
  if (!module?.default) {
    throw new Error(
      `Remote module "${exposedModule}" not found in "${remoteName}"`
    );
  }
  if (typeof module.default.inject !== 'function') {
    throw new Error('Remote module does not export an "inject" function');
  }
  return module.default;
}

/**
 * Micro Frontend Content Component
 * Handles the actual loading and injection of the remote module
 */
const MicroFrontendContent: React.FC<{ appName: string }> = ({ appName }) => {
  const { config: appConfig } = useAppConfig();
  const [remote, setRemote] = useState<RemoteModule | null>(null);
  const [error, setError] = useState<Error | null>(null);
  const containerId = `mfe-${appName}-${useId()}`;

  const microFrontendConfig = getMicroFrontendConfig(appName);

  useEffect(() => {
    if (!microFrontendConfig) {
      setError(
        new Error(
          `Micro frontend "${appName}" is not registered in the registry.`
        )
      );
      return;
    }

    let isCurrent = true;
    loadRemoteModule(microFrontendConfig).then(
      (module) => {
        if (isCurrent) {
          setRemote(module);
        }
      },
      (err) => {
        console.error('[MicroFrontendApp] Error loading %s:', appName, err);
        if (isCurrent) {
          setError(
            err instanceof Error
              ? err
              : new Error('Failed to load micro frontend')
          );
        }
      }
    );
    return () => {
      isCurrent = false;
    };
  }, [appName, microFrontendConfig]);

  // A new config, for example after the sign-in, goes to the running app.
  useEffect(() => {
    remote?.inject(containerId, {
      config: {
        ...appConfig,
        appContext: { ...appConfig?.appContext, basePath: `/${appName}` },
      },
    });
  }, [remote, containerId, appConfig, appName]);

  // A layout effect ends while the element is still in the page. The cleanup
  // of useEffect runs too late: the app does not find its element then.
  useLayoutEffect(
    () => () => remote?.unmount(containerId),
    [remote, containerId]
  );

  // Show error state
  if (error) {
    return (
      <ErrorBoundaryFallback error={error} onReset={() => setError(null)} />
    );
  }

  // Render the container where micro frontend will be injected
  // Show loading spinner as overlay while loading
  return (
    <div
      style={{
        height: '100%',
        width: '100%',
        minHeight: '400px',
        position: 'relative',
      }}
    >
      {!remote && (
        <div
          style={{
            position: 'absolute',
            top: 0,
            left: 0,
            right: 0,
            bottom: 0,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            backgroundColor: 'rgba(255, 255, 255, 0.9)',
            zIndex: 1000,
          }}
        >
          <Spin
            size="large"
            tip={`Loading ${microFrontendConfig?.displayName || appName}...`}
          >
            <div style={{ padding: 40 }} />
          </Spin>
        </div>
      )}
      <div
        id={containerId}
        style={{
          height: '100%',
          width: '100%',
        }}
      />
    </div>
  );
};

interface MicroFrontendAppProps {
  /** Optional app name override - if not provided, reads from URL params */
  appName?: string;
}

/**
 * Main Micro Frontend App Component
 *
 * Entry point for all micro frontend routes.
 * Reads app name from URL or props and delegates to MicroFrontendContent.
 */
const MicroFrontendApp: React.FC<MicroFrontendAppProps> = (props) => {
  const { appName: urlAppName } = useParams<{ appName: string }>();
  const navigate = useNavigate();

  // Use prop if provided, otherwise fall back to URL param
  const appName = props.appName || urlAppName;

  // Validate app name
  if (!appName) {
    console.error('[MicroFrontendApp] No app name provided in route');
    navigate('/');
    return null;
  }

  const microFrontendConfig = getMicroFrontendConfig(appName);

  // Validate app is registered
  if (!microFrontendConfig) {
    console.error(
      '[MicroFrontendApp] Micro frontend "%s" not found in registry',
      String(appName)
    );

    return (
      <ErrorBoundaryFallback
        error={
          new Error(
            `Micro frontend "${appName}" is not available. Please check the URL or contact support.`
          )
        }
        onReset={() => navigate('/')}
      />
    );
  }

  return (
    <ErrorBoundary>
      {/* The key gives each app its own element. */}
      <MicroFrontendContent key={appName} appName={appName} />
    </ErrorBoundary>
  );
};

export default MicroFrontendApp;
