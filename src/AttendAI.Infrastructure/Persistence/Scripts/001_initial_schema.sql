-- Phase 1 schema.
-- Instants are timestamptz (UTC). Work dates, holidays and leave are plain dates in the
-- organization's time zone. An attendance work_date is the local date on which the shift starts.

CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE organizations (
    id          uuid PRIMARY KEY,
    name        text NOT NULL UNIQUE,
    time_zone   text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE departments (
    id               uuid PRIMARY KEY,
    organization_id  uuid NOT NULL REFERENCES organizations (id),
    name             text NOT NULL,
    UNIQUE (organization_id, name),
    UNIQUE (id, organization_id)
);

CREATE SEQUENCE employee_code_seq;

CREATE TABLE employees (
    id               uuid PRIMARY KEY,
    organization_id  uuid NOT NULL,
    department_id    uuid NOT NULL,
    employee_code    text NOT NULL,
    first_name       text NOT NULL,
    last_name        text NOT NULL,
    email            text NOT NULL,
    password_hash    text NOT NULL,
    hire_date        date NOT NULL,
    is_active        boolean NOT NULL DEFAULT true,
    created_at       timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, employee_code),
    -- The department must belong to the same organization as the employee.
    FOREIGN KEY (department_id, organization_id) REFERENCES departments (id, organization_id)
);
CREATE UNIQUE INDEX ux_employees_email ON employees (lower(email));
CREATE INDEX ix_employees_department ON employees (department_id);

CREATE TABLE roles (
    id    smallint PRIMARY KEY,
    name  text NOT NULL UNIQUE
);
INSERT INTO roles (id, name) VALUES (1, 'Admin'), (2, 'Manager'), (3, 'Employee');

CREATE TABLE employee_roles (
    employee_id  uuid NOT NULL REFERENCES employees (id),
    role_id      smallint NOT NULL REFERENCES roles (id),
    PRIMARY KEY (employee_id, role_id)
);

CREATE TABLE shifts (
    id                uuid PRIMARY KEY,
    organization_id   uuid NOT NULL REFERENCES organizations (id),
    name              text NOT NULL,
    start_time        time NOT NULL,
    end_time          time NOT NULL,
    grace_minutes     integer NOT NULL CHECK (grace_minutes >= 0),
    half_day_minutes  integer NOT NULL CHECK (half_day_minutes > 0),
    is_default        boolean NOT NULL DEFAULT false,
    UNIQUE (organization_id, name),
    CHECK (start_time <> end_time)
);
CREATE UNIQUE INDEX ux_shifts_default ON shifts (organization_id) WHERE is_default;

CREATE TABLE employee_shifts (
    id              uuid PRIMARY KEY,
    employee_id     uuid NOT NULL REFERENCES employees (id),
    shift_id        uuid NOT NULL REFERENCES shifts (id),
    effective_from  date NOT NULL,
    effective_to    date,
    CHECK (effective_to IS NULL OR effective_to >= effective_from),
    -- An employee has at most one shift on any date.
    EXCLUDE USING gist (employee_id WITH =, daterange(effective_from, effective_to, '[]') WITH &&)
);

CREATE TABLE attendance_records (
    id              uuid PRIMARY KEY,
    employee_id     uuid NOT NULL REFERENCES employees (id),
    work_date       date NOT NULL,
    shift_id        uuid REFERENCES shifts (id),
    check_in_at     timestamptz,
    check_out_at    timestamptz,
    worked_minutes  integer NOT NULL DEFAULT 0 CHECK (worked_minutes >= 0),
    status          text NOT NULL
        CHECK (status IN ('Present', 'Late', 'HalfDay', 'Absent', 'MissingCheckout', 'OnLeave')),
    UNIQUE (employee_id, work_date),
    CHECK (check_out_at IS NULL OR (check_in_at IS NOT NULL AND check_out_at >= check_in_at)),
    CHECK (status NOT IN ('Absent', 'OnLeave') OR check_in_at IS NULL),
    CHECK (status IN ('Absent', 'OnLeave') OR check_in_at IS NOT NULL)
);
CREATE INDEX ix_attendance_records_date ON attendance_records (work_date);

CREATE TABLE attendance_events (
    id           uuid PRIMARY KEY,
    employee_id  uuid NOT NULL REFERENCES employees (id),
    event_type   text NOT NULL CHECK (event_type IN ('CheckIn', 'CheckOut')),
    occurred_at  timestamptz NOT NULL
);
CREATE INDEX ix_attendance_events_employee ON attendance_events (employee_id, occurred_at);

CREATE TABLE leave_requests (
    id           uuid PRIMARY KEY,
    employee_id  uuid NOT NULL REFERENCES employees (id),
    leave_type   text NOT NULL CHECK (leave_type IN ('Annual', 'Sick', 'Casual')),
    start_date   date NOT NULL,
    end_date     date NOT NULL,
    days         integer NOT NULL CHECK (days > 0),
    reason       text NOT NULL,
    status       text NOT NULL CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    created_at   timestamptz NOT NULL,
    decided_by   uuid REFERENCES employees (id),
    decided_at   timestamptz,
    CHECK (end_date >= start_date),
    CHECK ((status = 'Pending') = (decided_by IS NULL)),
    CHECK ((decided_by IS NULL) = (decided_at IS NULL)),
    CHECK (decided_by <> employee_id),
    -- Live requests for one employee cannot overlap.
    EXCLUDE USING gist (employee_id WITH =, daterange(start_date, end_date, '[]') WITH &&)
        WHERE (status <> 'Rejected')
);

CREATE TABLE leave_balances (
    employee_id    uuid NOT NULL REFERENCES employees (id),
    leave_type     text NOT NULL CHECK (leave_type IN ('Annual', 'Sick', 'Casual')),
    year           integer NOT NULL,
    entitled_days  integer NOT NULL CHECK (entitled_days >= 0),
    used_days      integer NOT NULL DEFAULT 0,
    PRIMARY KEY (employee_id, leave_type, year),
    CHECK (used_days BETWEEN 0 AND entitled_days)
);

CREATE TABLE holidays (
    id               uuid PRIMARY KEY,
    organization_id  uuid NOT NULL REFERENCES organizations (id),
    holiday_date     date NOT NULL,
    name             text NOT NULL,
    UNIQUE (organization_id, holiday_date)
);

CREATE TABLE attendance_policies (
    id               uuid PRIMARY KEY,
    organization_id  uuid NOT NULL REFERENCES organizations (id),
    name             text NOT NULL,
    UNIQUE (organization_id, name)
);

CREATE TABLE policy_versions (
    id              uuid PRIMARY KEY,
    policy_id       uuid NOT NULL REFERENCES attendance_policies (id),
    version_number  integer NOT NULL CHECK (version_number > 0),
    effective_from  date NOT NULL,
    content         text NOT NULL,
    UNIQUE (policy_id, version_number)
);

CREATE TABLE correction_requests (
    id                      uuid PRIMARY KEY,
    employee_id             uuid NOT NULL REFERENCES employees (id),
    work_date               date NOT NULL,
    requested_check_in_at   timestamptz,
    requested_check_out_at  timestamptz,
    reason                  text NOT NULL,
    status                  text NOT NULL CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    created_at              timestamptz NOT NULL,
    CHECK (requested_check_in_at IS NOT NULL OR requested_check_out_at IS NOT NULL),
    CHECK (requested_check_out_at > requested_check_in_at)
);
CREATE UNIQUE INDEX ux_correction_requests_pending
    ON correction_requests (employee_id, work_date) WHERE status = 'Pending';

CREATE TABLE correction_approvals (
    id                     uuid PRIMARY KEY,
    correction_request_id  uuid NOT NULL UNIQUE REFERENCES correction_requests (id),
    approver_id            uuid NOT NULL REFERENCES employees (id),
    decision               text NOT NULL CHECK (decision IN ('Approved', 'Rejected')),
    comments               text,
    decided_at             timestamptz NOT NULL
);

CREATE TABLE audit_logs (
    id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    organization_id    uuid NOT NULL REFERENCES organizations (id),
    actor_employee_id  uuid REFERENCES employees (id),
    action             text NOT NULL,
    entity_type        text NOT NULL,
    entity_id          uuid NOT NULL,
    occurred_at        timestamptz NOT NULL
);
CREATE INDEX ix_audit_logs_entity ON audit_logs (entity_type, entity_id);
