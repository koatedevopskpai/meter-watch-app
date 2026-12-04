import { useCallback, useEffect, useState } from 'react';
import { api, type Anomaly, type AppConfig, type PropertyDetail, type PropertySummary } from './api';
import { AnomalyPanel } from './components/AnomalyPanel';
import { McpExplorer } from './components/McpExplorer';
import { PropertyList } from './components/PropertyList';
import { PropertyPanel } from './components/PropertyPanel';

type View = 'console' | 'mcp';

// The API caps anomaly results at 100; one property's meters stay well inside that.
const PROPERTY_ANOMALY_LIMIT = 100;

function viewFromHash(): View {
  return window.location.hash === '#mcp' ? 'mcp' : 'console';
}

export default function App() {
  const [view, setView] = useState<View>(viewFromHash);
  const [config, setConfig] = useState<AppConfig | null>(null);
  const [properties, setProperties] = useState<PropertySummary[]>([]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [detail, setDetail] = useState<PropertyDetail | null>(null);
  const [anomalies, setAnomalies] = useState<Anomaly[]>([]);
  // Scoped to the selected property so a meter card never depends on the capped portfolio list.
  const [propertyAnomalies, setPropertyAnomalies] = useState<Anomaly[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const loadOverview = useCallback(async () => {
    const [nextProperties, nextAnomalies, nextConfig] = await Promise.all([
      api.properties(),
      api.anomalies(),
      api.config(),
    ]);

    setProperties(nextProperties);
    setAnomalies(nextAnomalies);
    setConfig(nextConfig);
    setSelectedId((current) => current ?? nextProperties[0]?.id ?? null);
  }, []);

  useEffect(() => {
    let cancelled = false;

    loadOverview()
      .catch((caught: unknown) => {
        if (!cancelled) {
          setError(caught instanceof Error ? caught.message : 'Could not load the console.');
        }
      })
      .finally(() => {
        if (!cancelled) {
          setLoading(false);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [loadOverview]);

  useEffect(() => {
    if (!selectedId) {
      setDetail(null);
      setPropertyAnomalies([]);
      return;
    }

    let cancelled = false;

    Promise.all([
      api.property(selectedId),
      api.anomalies({ propertyId: selectedId, limit: PROPERTY_ANOMALY_LIMIT }),
    ])
      .then(([nextDetail, nextPropertyAnomalies]) => {
        if (!cancelled) {
          setDetail(nextDetail);
          setPropertyAnomalies(nextPropertyAnomalies);
        }
      })
      .catch((caught: unknown) => {
        if (!cancelled) {
          setError(caught instanceof Error ? caught.message : 'Could not load the property.');
        }
      });

    return () => {
      cancelled = true;
    };
  }, [selectedId]);

  useEffect(() => {
    const onHashChange = () => setView(viewFromHash());
    window.addEventListener('hashchange', onHashChange);
    return () => window.removeEventListener('hashchange', onHashChange);
  }, []);

  function navigate(next: View) {
    setView(next);
    window.history.replaceState(null, '', next === 'mcp' ? '#mcp' : '#');
  }

  async function refreshSelectedProperty() {
    if (!selectedId) {
      return;
    }

    try {
      const [nextDetail, nextAnomalies, nextPropertyAnomalies] = await Promise.all([
        api.property(selectedId),
        api.anomalies(),
        api.anomalies({ propertyId: selectedId, limit: PROPERTY_ANOMALY_LIMIT }),
      ]);
      setDetail(nextDetail);
      setAnomalies(nextAnomalies);
      setPropertyAnomalies(nextPropertyAnomalies);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'Could not refresh the property.');
    }
  }

  return (
    <div className="app">
      <header className="topbar">
        <div className="brand">
          <span className="brand-mark" aria-hidden="true">
            MW
          </span>
          <div>
            <h1>Meter Watch</h1>
            <p>Utility anomaly console for property managers</p>
          </div>
        </div>

        <nav className="topbar-nav" aria-label="Sections">
          <button
            type="button"
            className={view === 'console' ? 'active' : ''}
            aria-current={view === 'console' ? 'page' : undefined}
            onClick={() => navigate('console')}
          >
            Console
          </button>
          <button
            type="button"
            className={view === 'mcp' ? 'active' : ''}
            aria-current={view === 'mcp' ? 'page' : undefined}
            onClick={() => navigate('mcp')}
          >
            MCP Explorer
          </button>
        </nav>

        <div className="topbar-meta">
          {config?.writesEnabled ? (
            <span className="badge badge-write">Local writes on</span>
          ) : (
            <span className="badge badge-readonly">Read-only demo</span>
          )}
        </div>
      </header>

      {view === 'mcp' ? (
        <main className="content mcp-page">
          <McpExplorer />
        </main>
      ) : (
      <main className="layout">
        <aside className="sidebar" aria-label="Properties">
          <div className="sidebar-head">
            <h2>Properties</h2>
            <span className="count">{properties.length}</span>
          </div>
          <PropertyList
            properties={properties}
            selectedId={selectedId}
            onSelect={setSelectedId}
          />
        </aside>

        <section className="content">
          {error && (
            <div className="error-banner" role="alert">
              <span>{error}</span>
              <button type="button" className="link-button" onClick={() => setError(null)}>
                Dismiss
              </button>
            </div>
          )}

          <AnomalyPanel
            anomalies={anomalies}
            thresholdPercent={config?.anomalyThresholdPercent ?? 20}
            onSelectProperty={setSelectedId}
          />

          {loading && <p className="muted">Loading console…</p>}

          {!loading && detail && (
            <PropertyPanel
              property={detail}
              anomalies={propertyAnomalies}
              writesEnabled={config?.writesEnabled ?? false}
              onReadingAdded={refreshSelectedProperty}
            />
          )}

          {!loading && !detail && !error && (
            <p className="muted">Select a property to see its meters.</p>
          )}
        </section>
      </main>
      )}
    </div>
  );
}
