using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Posted sales documents are immutable in the database, not only in the service (fixed decision 18). The guards bind every
    /// role, the owner and <c>erpcore_app</c> alike, and refuse with SQLSTATE <c>23001</c> and the message
    /// <c>sales.document_immutable</c>. Drafts stay fully editable: the posting writes its line costs and amounts before the header
    /// leaves <c>draft</c>, in the same transaction, so the child trigger never sees a posted parent during a posting. The stored PDF
    /// rows are append-only, so their bytes and hash can never be rewritten.
    /// </summary>
    internal partial class AddPostedDocumentGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_invoice() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.status <> 'draft' THEN
                            RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                                DETAIL = 'A sales document is inserted as a draft.';
                        END IF;
                        RETURN NEW;
                    END IF;

                    IF OLD.status = 'posted' THEN
                        RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A posted sales document never changes.';
                    END IF;

                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    IF NEW.status = 'posted' AND (NEW.number IS NULL OR NEW.posted_at IS NULL) THEN
                        RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                            DETAIL = 'Posting fills the number and the posting time.';
                    END IF;

                    IF NEW.status <> OLD.status AND NEW.status <> 'posted' THEN
                        RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A draft only moves to posted.';
                    END IF;

                    RETURN NEW;
                END;
                $$;

                CREATE FUNCTION sales.guard_invoice_line() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                BEGIN
                    -- Fail closed: the parent must be a draft the invoking role can actually see. Row-level security hides another
                    -- company's invoice, and a lookup that merely compares status would then read NULL and wave the write through.
                    IF TG_OP = 'DELETE' THEN
                        IF NOT EXISTS (
                            SELECT 1 FROM sales.invoices WHERE id = OLD.invoice_id AND status = 'draft'
                        ) THEN
                            RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                                DETAIL = 'A posted document keeps its lines.';
                        END IF;
                        RETURN OLD;
                    END IF;

                    IF NOT EXISTS (
                        SELECT 1 FROM sales.invoices WHERE id = NEW.invoice_id AND status = 'draft'
                    ) THEN
                        RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A posted document keeps its lines.';
                    END IF;

                    IF TG_OP = 'UPDATE' AND NEW.invoice_id <> OLD.invoice_id THEN
                        RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                            DETAIL = 'A line never moves to another document.';
                    END IF;

                    RETURN NEW;
                END;
                $$;

                CREATE FUNCTION sales.guard_invoice_document() RETURNS trigger
                    LANGUAGE plpgsql
                AS $$
                BEGIN
                    RAISE EXCEPTION 'sales.document_immutable' USING ERRCODE = '23001',
                        DETAIL = 'A stored invoice document is append-only.';
                END;
                $$;

                CREATE TRIGGER guard_invoice BEFORE INSERT OR UPDATE OR DELETE ON sales.invoices
                    FOR EACH ROW EXECUTE FUNCTION sales.guard_invoice();
                CREATE TRIGGER guard_invoice_line BEFORE INSERT OR UPDATE OR DELETE ON sales.invoice_lines
                    FOR EACH ROW EXECUTE FUNCTION sales.guard_invoice_line();
                CREATE TRIGGER guard_invoice_document BEFORE UPDATE OR DELETE ON sales.invoice_documents
                    FOR EACH ROW EXECUTE FUNCTION sales.guard_invoice_document();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER guard_invoice_document ON sales.invoice_documents;
                DROP TRIGGER guard_invoice_line ON sales.invoice_lines;
                DROP TRIGGER guard_invoice ON sales.invoices;
                DROP FUNCTION sales.guard_invoice_document();
                DROP FUNCTION sales.guard_invoice_line();
                DROP FUNCTION sales.guard_invoice();
                """);
        }
    }
}
