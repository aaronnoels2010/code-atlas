000010 IDENTIFICATION DIVISION.                                         ORDERS01
000020 PROGRAM-ID. ORDERS.                                              ORDERS02
000030* ORDER ENTRY MAIN PROGRAM, FIXED FORMAT.                         ORDERS03
000040 ENVIRONMENT DIVISION.                                            ORDERS04
000050 INPUT-OUTPUT SECTION.                                            ORDERS05
000060 FILE-CONTROL.                                                    ORDERS06
000070     SELECT ORDER-FILE ASSIGN TO ORDDD                            ORDERS07
000080         ORGANIZATION IS INDEXED                                  ORDERS08
000090         ACCESS MODE IS DYNAMIC                                   ORDERS09
000100         RECORD KEY IS FD-ORD-KEY.                                ORDERS10
000110     SELECT REPORT-FILE ASSIGN TO RPTDD                           ORDERS11
000120         ORGANIZATION IS SEQUENTIAL.                              ORDERS12
000130 DATA DIVISION.                                                   ORDERS13
000140 FILE SECTION.                                                    ORDERS14
000150 FD  ORDER-FILE.                                                  ORDERS15
000160 01  ORDER-REC.                                                   ORDERS16
000170     05  FD-ORD-KEY          PIC X(10).                           ORDERS17
000180     05  FD-ORD-DATA         PIC X(70).                           ORDERS18
000190 FD  REPORT-FILE.                                                 ORDERS19
000200 01  REPORT-LINE             PIC X(132).                          ORDERS20
000210 WORKING-STORAGE SECTION.                                         ORDERS21
000220 77  WS-COUNT                PIC 9(4) VALUE 0.                    ORDERS22
000230 77  WS-PROG-NAME            PIC X(8) VALUE 'PRICING'.            ORDERS23
000240 01  WS-FLAGS.                                                    ORDERS24
000250     05  WS-STATUS           PIC X.                               ORDERS25
000260         88  ORD-OPEN        VALUE 'O'.                           ORDERS26
000270         88  ORD-CLOSED      VALUE 'C'.                           ORDERS27
000280     05  FILLER              PIC X(3).                            ORDERS28
000290     05  WS-TOTAL-AREA.                                           ORDERS29
000300         10  WS-TOTAL        PIC S9(7)V99 COMP-3.                 ORDERS30
000310         10  WS-TOTAL-X      REDEFINES WS-TOTAL PIC X(5).         ORDERS31
000320     05  WS-TABLE            PIC 9(3) OCCURS 5 TIMES.             ORDERS32
000330 01  WS-MESSAGE              PIC X(60) VALUE                      ORDERS33
000340     'THIS LITERAL IS LONG AND CONTINUES ON THE NEXT LINE OF SOURCORDERS34
000350-    'E CODE'.                                                    ORDERS35
000360 COPY ORDREC.                                                     ORDERS36
000370 COPY CUSTREC REPLACING ==:TAG:== BY ==ORD==.                     ORDERS37
000380 COPY NOCOPY1.                                                    ORDERS38
000390     EXEC SQL INCLUDE SQLINC END-EXEC.                            ORDERS39
000400 LINKAGE SECTION.                                                 ORDERS40
000410 01  DFHCOMMAREA             PIC X(100).                          ORDERS41
000420 PROCEDURE DIVISION.                                              ORDERS42
000430 MAIN-SECTION SECTION.                                            ORDERS43
000440 MAIN-PARA.                                                       ORDERS44
000450     PERFORM INIT-PARA *> PERFORM NOWHERE-PARA                    ORDERS45
000460     PERFORM STEP-A THRU STEP-C                                   ORDERS46
000470     PERFORM CALC-PARA 3 TIMES                                    ORDERS47
000480     PERFORM CHECK-PARA UNTIL WS-COUNT > 9                        ORDERS48
000490     PERFORM DB-SECTION                                           ORDERS49
000500     PERFORM CICS-SECTION                                         ORDERS50
000510     CALL 'PRICING' USING WS-TOTAL                                ORDERS51
000520     CALL 'MISSING1'                                              ORDERS52
000530     CALL WS-PROG-NAME                                            ORDERS53
000540     GO TO DONE-PARA.                                             ORDERS54
000550 INIT-PARA.                                                       ORDERS55
000560* COMMENT LINE BETWEEN PARAGRAPHS                                 ORDERS56
000570     MOVE ZERO TO WS-COUNT                                        ORDERS57
000580D    CALL 'DEBUGPGM'                                              ORDERS58
000590     OPEN INPUT ORDER-FILE.                                       ORDERS59
000600 STEP-A.                                                          ORDERS60
000610     ADD 1 TO WS-COUNT.                                           ORDERS61
000620 STEP-B.                                                          ORDERS62
000630     ADD 2 TO WS-COUNT.                                           ORDERS63
000640 STEP-C.                                                          ORDERS64
000650     ADD 3 TO WS-COUNT.                                           ORDERS65
000660 CALC-PARA.                                                       ORDERS66
000670     ADD 1 TO WS-COUNT.                                           ORDERS67
000680 CHECK-PARA.                                                      ORDERS68
000690     ADD 1 TO WS-COUNT.                                           ORDERS69
000700 DONE-PARA.                                                       ORDERS70
000710     GOBACK.                                                      ORDERS71
000720 DB-SECTION SECTION.                                              ORDERS72
000730 DB-SELECT-PARA.                                                  ORDERS73
000740     EXEC SQL                                                     ORDERS74
000750         SELECT COUNT(*) INTO :WS-COUNT                           ORDERS75
000760           FROM ORDERS_T O JOIN CUSTOMERS_T C                     ORDERS76
000770             ON O.CUST_ID = C.CUST_ID                             ORDERS77
000780     END-EXEC.                                                    ORDERS78
000790 DB-INSERT-PARA.                                                  ORDERS79
000800     EXEC SQL                                                     ORDERS80
000810         INSERT INTO ORDERS_T (ORD_ID) VALUES (:ORD-ID)           ORDERS81
000820     END-EXEC.                                                    ORDERS82
000830 DB-UPDATE-PARA.                                                  ORDERS83
000840     EXEC SQL                                                     ORDERS84
000850         UPDATE CUSTOMERS_T SET CUST_NAME = :ORD-CUST-NAME        ORDERS85
000860          WHERE CUST_ID = :ORD-CUST-ID                            ORDERS86
000870     END-EXEC.                                                    ORDERS87
000880 DB-DELETE-PARA.                                                  ORDERS88
000890     EXEC SQL                                                     ORDERS89
000900         DELETE FROM ORDERS_T WHERE ORD_ID = :ORD-ID              ORDERS90
000910     END-EXEC.                                                    ORDERS91
000920 CICS-SECTION SECTION.                                            ORDERS92
000930 CICS-PARA.                                                       ORDERS93
000940     EXEC CICS LINK PROGRAM('AUDITLOG')                           ORDERS94
000950          COMMAREA(WS-MESSAGE) END-EXEC                           ORDERS95
000960     EXEC CICS XCTL PROGRAM('ORDERS2') END-EXEC                   ORDERS96
000970     EXEC CICS READ FILE('ORDFILE') INTO(ORDER-REC)               ORDERS97
000980          RIDFLD(FD-ORD-KEY) END-EXEC                             ORDERS98
000990     EXEC CICS START TRANSID('ORD2') END-EXEC.                    ORDERS99
