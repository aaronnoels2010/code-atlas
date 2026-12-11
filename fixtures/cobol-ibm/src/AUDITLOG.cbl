000010 IDENTIFICATION DIVISION.                                         AUDITLOG
000020 PROGRAM-ID. AUDITLOG.                                            AUDITLOG
000030* AUDIT WRITER, NO SECTIONS.                                      AUDITLOG
000040* ----------------------------------------------------------      AUDITLOG
000050* CHANGE LOG                                                      AUDITLOG
000060* 2001-03-01  INITIAL VERSION                                     AUDITLOG
000070* 2004-11-12  ADDED THE LINKAGE PARAMETER                         AUDITLOG
000080* 2009-06-30  MOVED THE LOGIC OUT OF THE MAIN PROGRAM             AUDITLOG
000090* 2014-02-18  NO FUNCTIONAL CHANGE, COMMENTS ONLY                 AUDITLOG
000100* 2018-09-05  REVIEWED FOR THE NEW COMPILER LEVEL                 AUDITLOG
000110* 2021-01-20  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000120* 2022-05-02  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000130* 2023-04-11  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000140* 2024-08-23  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000150* 2025-02-14  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000160* 2026-01-09  REVIEWED AGAIN, NO CHANGE                           AUDITLOG
000170* ----------------------------------------------------------      AUDITLOG
000180 DATA DIVISION.                                                   AUDITLOG
000190 WORKING-STORAGE SECTION.                                         AUDITLOG
000200 01  WS-AUDIT-LINE           PIC X(80).                           AUDITLOG
000210 LOCAL-STORAGE SECTION.                                           AUDITLOG
000220 01  LS-WORK                 PIC X(10).                           AUDITLOG
000230 LINKAGE SECTION.                                                 AUDITLOG
000240 01  LS-DATA                 PIC X(80).                           AUDITLOG
000250 PROCEDURE DIVISION USING LS-DATA.                                AUDITLOG
000260 LOG-PARA.                                                        AUDITLOG
000270     MOVE LS-DATA TO WS-AUDIT-LINE                                AUDITLOG
000280     EXEC CICS WRITEQ TD QUEUE('AUDQ') FROM(WS-AUDIT-LINE)        AUDITLOG
000290          END-EXEC                                                AUDITLOG
000300     GOBACK.                                                      AUDITLOG
