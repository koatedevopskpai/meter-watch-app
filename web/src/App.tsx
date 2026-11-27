import { useCallback, useEffect, useState } from 'react';
import { api, type Anomaly, type AppConfig, type PropertyDetail, type PropertySummary } from './api';
import { AnomalyPanel } from './components/AnomalyPanel';
import { PropertyList } from './components/PropertyList';
import { PropertyPanel } from './components/PropertyPanel';

export default function App() {
  const [config, setConfig] = useState<AppConfig | null>(null);
  const [properties, setProperties] = useState<PropertySummary[]>([]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [detail, setDetail] = useState<PropertyDetail | null>(null);
  const [anomalies, setAnomalies] = useState<Anomaly[]>([]);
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
      return;
    }

    let cancelled = false;

    api
      .property(selectedId)
      .then((nextDetail) => {
        if (!cancelled) {
          setDetail(nextDetail);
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

  async function refreshSelectedProperty() {
    if (!selectedId) {
      return;
    }

    try {
      const [nextDetail, nextAnomalies] = await Promise.all([
        api.property(selectedId),
        api.anomalies(),
      ]);
      setDetail(nextDetail);
      setAnomalies(nextAnomalies);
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

        <div className="topbar-meta">
          {config?.writesEnabled ? (
            <span className="badge badge-write">Local writes on</span>
          ) : (
            <span className="badge badge-readonly">Read-only demo</span>
          )}
        </div>
      </header>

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

          <AnomalyPanel anomalies={anomalies} onSelectProperty={setSelectedId} />

          {loading && <p className="muted">Loading console…</p>}

          {!loading && detail && (
            <PropertyPanel
              property={detail}
              writesEnabled={config?.writesEnabled ?? false}
              onReadingAdded={refreshSelectedProperty}
            />
          )}

          {!loading && !detail && !error && (
            <p className="muted">Select a property to see its meters.</p>
          )}
        </section>
      </main>
    </div>
  );
}
