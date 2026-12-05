begin;

create table cases (
    id uuid primary key,
    external_ref text not null unique,
    property_id uuid,
    meter_id uuid,
    status text not null check (
        status in (
            'created',
            'running',
            'waiting_approval',
            'waiting_event',
            'completed',
            'failed',
            'cancelled'
        )
    ),
    version integer not null default 0,
    budget jsonb not null default '{}'::jsonb,
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create table case_steps (
    id uuid primary key,
    case_id uuid not null references cases (id) on delete cascade,
    seq integer not null,
    kind text not null check (kind in ('model', 'tool', 'check')),
    agent text not null,
    status text not null check (status in ('ok', 'error', 'skipped')),
    attempt integer not null default 1 check (attempt >= 1),
    input jsonb,
    output jsonb,
    prompt_tokens integer check (prompt_tokens >= 0),
    completion_tokens integer check (completion_tokens >= 0),
    cost_usd numeric(10, 6) check (cost_usd >= 0),
    started_at timestamptz,
    finished_at timestamptz,
    unique (case_id, seq, attempt)
);

create table case_events (
    id bigserial primary key,
    case_id uuid not null references cases (id) on delete cascade,
    seq integer not null,
    type text not null,
    payload jsonb not null,
    created_at timestamptz not null default now(),
    unique (case_id, seq)
);

create index cases_status_idx on cases (status);
create index case_steps_case_seq_idx on case_steps (case_id, seq);
create index case_events_case_seq_idx on case_events (case_id, seq);

commit;
