from __future__ import annotations

import json
from uuid import UUID, uuid4

import asyncpg

from ..agent.recorder import StepPayload
from ..contracts.case import EvalCase


class PostgresCaseRepository:
    """Writes the case, its insert-only step projection and its append-only events."""

    def __init__(self, connection: asyncpg.Connection) -> None:
        self._connection = connection

    async def create_case(self, case: EvalCase) -> UUID:
        case_id = uuid4()
        budget = case.model_dump(by_alias=True, exclude_none=True)
        await self._connection.execute(
            """
            insert into cases (id, external_ref, status, budget)
            values ($1, $2, 'created', $3::jsonb)
            """,
            case_id,
            case.id,
            json.dumps(budget),
        )
        return case_id

    async def start_case(self, case_id: UUID) -> None:
        await self._connection.execute(
            """
            insert into case_events (case_id, seq, type, payload)
            values ($1, 1, 'case.started', '{}'::jsonb)
            """,
            case_id,
        )

    async def append_step(self, case_id: UUID, seq: int, step: StepPayload) -> None:
        payload = {
            "seq": seq,
            "kind": step.kind,
            "agent": step.agent,
            "status": step.status,
            "output": step.output,
            "promptTokens": step.prompt_tokens,
            "completionTokens": step.completion_tokens,
            "costUsd": step.cost_usd,
            "durationMs": step.duration_ms,
        }

        async with self._connection.transaction():
            await self._connection.execute(
                """
                insert into case_steps (
                    id, case_id, seq, kind, agent, status, attempt, output,
                    prompt_tokens, completion_tokens, cost_usd, started_at, finished_at
                )
                values (
                    $1, $2, $3, $4, $5, $6, 1, $7::jsonb,
                    $8, $9, $10, now() - ($11::int * interval '1 millisecond'), now()
                )
                """,
                uuid4(),
                case_id,
                seq,
                step.kind,
                step.agent,
                step.status,
                json.dumps(step.output),
                step.prompt_tokens,
                step.completion_tokens,
                step.cost_usd,
                step.duration_ms,
            )
            await self._connection.execute(
                """
                insert into case_events (case_id, seq, type, payload)
                values ($1, $2, 'step.completed', $3::jsonb)
                """,
                case_id,
                seq,
                json.dumps(payload),
            )

    async def finish_case(self, case_id: UUID, status: str, reason: str | None) -> None:
        await self._connection.execute(
            """
            update cases
            set status = $2, version = version + 1, updated_at = now()
            where id = $1
            """,
            case_id,
            status,
        )
        await self._connection.execute(
            """
            insert into case_events (case_id, seq, type, payload)
            select $1, coalesce(max(seq), 0) + 1, 'case.finished', $2::jsonb
            from case_events
            where case_id = $1
            """,
            case_id,
            json.dumps({"status": status, "reason": reason}),
        )

    async def steps(self, case_id: UUID) -> list[asyncpg.Record]:
        return await self._connection.fetch(
            """
            select seq, kind, agent, status, attempt, output
            from case_steps
            where case_id = $1
            order by seq, attempt
            """,
            case_id,
        )

    async def events(self, case_id: UUID) -> list[asyncpg.Record]:
        return await self._connection.fetch(
            """
            select seq, type, payload
            from case_events
            where case_id = $1
            order by seq
            """,
            case_id,
        )


class PostgresCaseRecorder:
    def __init__(self, repository: PostgresCaseRepository, case_id: UUID) -> None:
        self._repository = repository
        self._case_id = case_id
        self._seq = 1

    async def case_started(self) -> None:
        await self._repository.start_case(self._case_id)

    async def step(self, step: StepPayload) -> None:
        self._seq += 1
        await self._repository.append_step(self._case_id, self._seq, step)

    async def case_finished(self, status: str, reason: str | None) -> None:
        await self._repository.finish_case(self._case_id, status, reason)
