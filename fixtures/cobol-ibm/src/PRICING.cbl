000010 IDENTIFICATION DIVISION.                                         PRICING0
000020 PROGRAM-ID. PRICING.                                             PRICING0
000030* PRICE CALCULATION, NO SECTIONS.                                 PRICING0
000040* ----------------------------------------------------------      PRICING0
000050* CHANGE LOG                                                      PRICING0
000060* 2001-03-01  INITIAL VERSION                                     PRICING0
000070* 2004-11-12  ADDED THE LINKAGE PARAMETER                         PRICING0
000080* 2009-06-30  MOVED THE LOGIC OUT OF THE MAIN PROGRAM             PRICING0
000090* 2014-02-18  NO FUNCTIONAL CHANGE, COMMENTS ONLY                 PRICING0
000100* 2018-09-05  REVIEWED FOR THE NEW COMPILER LEVEL                 PRICING1
000110* 2021-01-20  REVIEWED AGAIN, NO CHANGE                           PRICING1
000120* 2022-05-02  REVIEWED AGAIN, NO CHANGE                           PRICING1
000130* 2023-04-11  REVIEWED AGAIN, NO CHANGE                           PRICING1
000140* 2024-08-23  REVIEWED AGAIN, NO CHANGE                           PRICING1
000150* 2025-02-14  REVIEWED AGAIN, NO CHANGE                           PRICING1
000160* 2026-01-09  REVIEWED AGAIN, NO CHANGE                           PRICING1
000170* ----------------------------------------------------------      PRICING1
000180 DATA DIVISION.                                                   PRICING1
000190 WORKING-STORAGE SECTION.                                         PRICING1
000200 77  WS-I                    PIC 9(2) COMP.                       PRICING2
000210 01  WS-RATES.                                                    PRICING2
000220     05  WS-RATE             PIC 9V99 OCCURS 5 TIMES.             PRICING2
000230 LINKAGE SECTION.                                                 PRICING2
000240 01  LS-TOTAL                PIC S9(7)V99 COMP-3.                 PRICING2
000250 PROCEDURE DIVISION USING LS-TOTAL.                               PRICING2
000260 PRICE-PARA.                                                      PRICING2
000270     PERFORM SCAN-PARA VARYING WS-I FROM 1 BY 1                   PRICING2
000280         UNTIL WS-I > 5                                           PRICING2
000290     CALL 'AUDITLOG' USING LS-TOTAL                               PRICING2
000300     GOBACK.                                                      PRICING3
000310 SCAN-PARA.                                                       PRICING3
000320     ADD 1 TO LS-TOTAL.                                           PRICING3
