SET NOCOUNT ON;
USE BillingAI;
GO

-- CREATE SCHEMA must be alone in its batch, hence EXEC
IF SCHEMA_ID(N'billing') IS NULL EXEC (N'CREATE SCHEMA billing');
GO

IF OBJECT_ID(N'billing.Customer') IS NULL
CREATE TABLE billing.Customer
(
    CustomerId varchar(10)   NOT NULL CONSTRAINT PK_Customer PRIMARY KEY,
    Name       nvarchar(100) NOT NULL
);

IF OBJECT_ID(N'billing.Invoice') IS NULL
CREATE TABLE billing.Invoice
(
    Reference  varchar(20)   NOT NULL CONSTRAINT PK_Invoice PRIMARY KEY,
    CustomerId varchar(10)   NOT NULL REFERENCES billing.Customer (CustomerId),
    Amount     decimal(12,2) NOT NULL,
    IssuedOn   date          NOT NULL,
    DueOn      date          NOT NULL,
    INDEX IX_Invoice_Customer (CustomerId, Reference)
);

IF OBJECT_ID(N'billing.Payment') IS NULL
CREATE TABLE billing.Payment
(
    PaymentId varchar(20)   NOT NULL CONSTRAINT PK_Payment PRIMARY KEY,
    Reference varchar(20)   NOT NULL REFERENCES billing.Invoice (Reference),
    Amount    decimal(12,2) NOT NULL,
    PaidOn    date          NOT NULL,
    Method    varchar(20)   NOT NULL,
    Status    varchar(20)   NOT NULL
        CONSTRAINT CK_Payment_Status CHECK (Status IN ('Succeeded', 'ReversalPending', 'Failed')),
    INDEX IX_Payment_Reference (Reference)
);
GO

-- Synthetic seed data; safe to run again
INSERT INTO billing.Customer (CustomerId, Name)
SELECT v.CustomerId, v.Name
FROM (VALUES ('C001', N'Demo Customer One'),
             ('C002', N'Demo Customer Two')) AS v (CustomerId, Name)
WHERE NOT EXISTS (SELECT 1 FROM billing.Customer AS c WHERE c.CustomerId = v.CustomerId);

INSERT INTO billing.Invoice (Reference, CustomerId, Amount, IssuedOn, DueOn)
SELECT v.Reference, v.CustomerId, v.Amount, v.IssuedOn, v.DueOn
FROM (VALUES ('INV-1001', 'C001', 4500, '2026-11-01', '2026-11-15'),
             ('INV-1002', 'C001', 4500, '2026-12-01', '2026-12-15'),
             ('INV-1003', 'C002', 2000, '2026-11-10', '2026-11-24'),
             ('INV-1004', 'C002', 2000, '2026-12-01', '2026-12-15'))
     AS v (Reference, CustomerId, Amount, IssuedOn, DueOn)
WHERE NOT EXISTS (SELECT 1 FROM billing.Invoice AS i WHERE i.Reference = v.Reference);

INSERT INTO billing.Payment (PaymentId, Reference, Amount, PaidOn, Method, Status)
SELECT v.PaymentId, v.Reference, v.Amount, v.PaidOn, v.Method, v.Status
FROM (VALUES ('P001', 'INV-1001', 4500, '2026-11-05', 'Card', 'Succeeded'),
             ('P002', 'INV-1001', 4500, '2026-11-05', 'Card', 'ReversalPending'),
             ('P003', 'INV-1002', 4500, '2026-12-05', 'Card', 'Succeeded'),
             ('P004', 'INV-1003', 2000, '2026-11-20', 'BankTransfer', 'Succeeded'))
     AS v (PaymentId, Reference, Amount, PaidOn, Method, Status)
WHERE NOT EXISTS (SELECT 1 FROM billing.Payment AS p WHERE p.PaymentId = v.PaymentId);
GO

-- Check: one row per invoice, with status calculated rather than stored
SELECT i.Reference, i.CustomerId, i.Amount,
       SUM(CASE WHEN p.Status = 'Succeeded'       THEN p.Amount ELSE 0 END) AS Paid,
       SUM(CASE WHEN p.Status = 'ReversalPending' THEN p.Amount ELSE 0 END) AS PendingReversal,
       CASE
           WHEN SUM(CASE WHEN p.Status = 'Succeeded' THEN p.Amount ELSE 0 END) >= i.Amount THEN 'Paid'
           WHEN i.DueOn < CAST(GETDATE() AS date) THEN 'Overdue'
           ELSE 'Open'
       END AS InvoiceStatus
FROM billing.Invoice AS i
LEFT JOIN billing.Payment AS p ON p.Reference = i.Reference
GROUP BY i.Reference, i.CustomerId, i.Amount, i.DueOn
ORDER BY i.Reference;
GO