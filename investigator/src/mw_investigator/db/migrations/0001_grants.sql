begin;

grant connect on database investigator to investigator_app;
grant usage on schema public to investigator_app;

-- cases move through statuses and use optimistic versioning
grant select, insert, update on cases to investigator_app;

-- steps are an insert-only projection of completed attempts
grant select, insert on case_steps to investigator_app;

-- events are append-only: no update, no delete
grant select, insert on case_events to investigator_app;
grant usage, select on sequence case_events_id_seq to investigator_app;

commit;
